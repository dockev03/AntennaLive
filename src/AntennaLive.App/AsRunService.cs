using AntennaLive.Audio;
using AntennaLive.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

public sealed class AsRunService(StudioPlayers players, AsRunRepository repository, ILogger<AsRunService> logger,
    PortalPlayRepository? portalPlays = null) : BackgroundService
{
    private readonly List<AsRunEntry> pending = new(128);
    private readonly List<OpenPassage> open = [];
    private readonly Dictionary<long, long> ends = [];
    private int failed;
    private int unsavedPlays;
    private volatile int openPlanSounds;
    private long drains;
    private volatile bool complete;

    public bool HasWriteError => Volatile.Read(ref failed) != 0;
    public long Dropped => players.Starts.Dropped;

    /// <summary>Adresse du portail associé, nulle sans association : aucun passage n'entre alors dans sa file (POR-05).</summary>
    internal Func<string?>? PortalAddress { get; set; }

    /// <summary>Cette exécution : les passages ouverts d'une autre ont été coupés par un arrêt brutal.</summary>
    internal string Session { get; } = Guid.NewGuid().ToString("D");

    /// <summary>Passages du portail terminés mais pas encore écrits : la file en base n'est pas complète.</summary>
    internal int UnsavedPortalPlays => Volatile.Read(ref unsavedPlays);

    /// <summary>Sons du plan partis à l'antenne et pas encore terminés.</summary>
    internal int OpenPlanSounds => openPlanSounds;

    /// <summary>Relevés complets, écriture comprise : le deuxième après un instant contient tout ce qui l'a précédé.</summary>
    internal long Drains => Interlocked.Read(ref drains);

    /// <summary>Le journal est arrêté et tout y est écrit.</summary>
    internal bool IsComplete => complete;

    private sealed record OpenPassage(string EventId, PlayerId Deck, long Passage, bool IsAdBreak)
    {
        public long Heard { get; set; }
        public long Written { get; set; }
        /// <summary>Le lecteur est passé à autre chose.</summary>
        public bool Gone { get; set; }
        public bool Ended { get; set; }

        /// <summary>Première position aussitôt, puis chaque seconde entendue : moins que les 2 s tolérées par le portail.</summary>
        public bool IsDue => Ended || (Heard > 0 && (Written == 0 || Heard - Written >= Player.SampleRate));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            await DrainAsync(stoppingToken).ConfigureAwait(false);
    }

    // The host stops audio before stopping this service, so there is no producer during the final drain.
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!await DrainAsync(cancellationToken).ConfigureAwait(false))
            return;
        ObservePositions();
        foreach (var passage in open)
            passage.Ended |= passage.Heard > 0;
        complete = await SaveProgressAsync(cancellationToken).ConfigureAwait(false);
        PublishOpen();
    }

    /// <summary>Faux si la base n'a pas pris les départs : ils restent en mémoire pour le prochain tour.</summary>
    internal async Task<bool> DrainAsync(CancellationToken token)
    {
        // Ordre : positions, fins, puis départs. Ainsi une fin lue a toujours son départ déjà lisible, et un lecteur
        // passé à autre chose a déjà déposé la fin du passage précédent.
        ObservePositions();
        while (players.Starts.TryReadEnd(out var end))
            ends[end.Passage] = end.Heard;

        bool saved = true;
        while (saved)
        {
            ReadStarts();
            if (pending.Count == 0)
                break;
            saved = await SaveStartsAsync(token).ConfigureAwait(false);
        }

        CloseEnded();
        if (!saved)
            return false;
        ends.Clear();
        if (await SaveProgressAsync(token).ConfigureAwait(false))
            Interlocked.Increment(ref drains);
        return true;
    }

    private void ObservePositions()
    {
        foreach (var passage in open)
        {
            var snapshot = players[passage.Deck].Snapshot;
            if (snapshot.Passage == passage.Passage)
                passage.Heard = snapshot.Heard;
            else
                passage.Gone = true;
        }
    }

    private void ReadStarts()
    {
        while (pending.Count < 128 && players.Starts.TryRead(out var start))
        {
            if (start.Rehearsal)
                continue; // Répétition (CON-26) : rien n'entre dans le journal de diffusion.
            var display = start.Display;
            string source = display.IsBackup ? "Backup" : start.Player.ToString();
            var origin = display.AdBreak ?? players.PortalOrigin(display.MediaId); // Écran, ou chronique (POR-09).
            var entry = new AsRunEntry(Guid.NewGuid().ToString("D"), start.At.UtcTicks, source, display.MediaId,
                start.RundownId, display.RundownItemId?.ToString("D"), display.Title, display.Artist)
            {
                OnAirDesk = start.RundownId is not null ? display.OnAirDesk : null,
                Portal = start.OnAir && (display.AdBreak is not null || display.MediaId is not null) &&
                    portalPlays is not null && PortalAddress?.Invoke() is { } address
                    ? new(address, Session, PortalSource(source), origin) : null
            };
            pending.Add(entry);
            if (entry.Portal is not null)
                open.Add(new(entry.EventId, start.Player, start.Passage, origin is not null));
        }
    }

    /// <summary>Nom du lecteur dans le contrat : <c>deck_a</c>, <c>wall_a</c>, <c>cartridge_1</c>, <c>backup</c>.</summary>
    private static string PortalSource(string source) =>
        source == "Backup" ? "backup" : $"{source[..^1]}_{source[^1]}".ToLowerInvariant();

    private void CloseEnded()
    {
        foreach (var passage in open)
        {
            if (ends.TryGetValue(passage.Passage, out long heard))
                (passage.Heard, passage.Ended) = (heard, true);
            else if (passage.Gone) // Fin perdue (tampon plein) : dernière position vue.
                passage.Ended = true;
        }
        open.RemoveAll(passage => passage is { Ended: true, Heard: 0 }); // Rien d'entendu : rien à envoyer.
        PublishOpen();
    }

    // Le nombre avant le drapeau : qui voit l'écran terminé voit aussi son passage en attente d'écriture.
    private void PublishOpen()
    {
        Volatile.Write(ref unsavedPlays, open.Count(passage => passage.Ended));
        openPlanSounds = open.Count(passage => passage is { IsAdBreak: true, Ended: false });
    }

    private async Task<bool> SaveStartsAsync(CancellationToken token)
    {
        try
        {
            var queued = await repository.AppendAsync(pending, token).ConfigureAwait(false);
            // Hors de la catégorie Musiques : le journal les garde, la file du portail non.
            var others = pending.Where(entry => entry.Portal is not null && !queued.Contains(entry.EventId))
                .Select(entry => entry.EventId).ToHashSet();
            open.RemoveAll(passage => others.Contains(passage.EventId));
            pending.Clear();
            Volatile.Write(ref failed, 0);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportFailure(ex);
            return false;
        }
    }

    /// <summary>Faux si la base n'a pas pris les positions : elles restent en mémoire.</summary>
    private async Task<bool> SaveProgressAsync(CancellationToken token)
    {
        var due = open.Where(passage => passage.IsDue).ToArray();
        if (due.Length == 0)
            return true;
        try
        {
            await portalPlays!.ProgressAsync([.. due.Select(passage =>
                new PortalPlayProgress(passage.EventId, Milliseconds(passage.Heard), passage.Ended))], token).ConfigureAwait(false);
            foreach (var passage in due)
                passage.Written = passage.Heard;
            open.RemoveAll(passage => passage.Ended);
            PublishOpen();
            Volatile.Write(ref failed, 0);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ReportFailure(ex);
            return false;
        }
    }

    private static long Milliseconds(long frames) => (frames * 1000 + Player.SampleRate - 1) / Player.SampleRate;

    private void ReportFailure(Exception error)
    {
        if (Interlocked.Exchange(ref failed, 1) == 0)
            logger.LogWarning("Écriture du journal de diffusion en attente : {ErrorType}", error.GetType().Name);
    }
}

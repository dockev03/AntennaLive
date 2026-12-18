using AntennaLive.Audio;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

public sealed record BackupTrack(string Path, string Title, string? Artist, string? CategoryColor)
{
    public long? MediaId { get; init; }
}

public enum BackupDeckState
{
    Playing,
    /// <summary>Le titre de secours est arrivé au bout : passer au suivant.</summary>
    Finished,
    /// <summary>Le lecteur A porte autre chose que le titre de secours : l'animateur a repris la main.</summary>
    TakenOver
}

public enum PanicPhase { Idle, Silencing, Backup }

/// <summary>Ce que la panique commande. Implémenté par la fenêtre principale, remplacé par un double dans les tests.</summary>
public interface IPanicOutputs
{
    void DisarmRundown();
    void CancelCartWallPress();
    bool FadeStop(PlayerId id, TimeSpan fade);
    bool Pause(PlayerId id);
    /// <summary>Joue sur le lecteur A en fondant ce qui y joue déjà.</summary>
    Task PlayBackupAsync(BackupTrack track, TimeSpan fadeOut, CancellationToken token, Func<bool>? canPlay = null);
    BackupDeckState DeckState(BackupTrack track);
}

public interface IBackupSource
{
    Task<IReadOnlyList<BackupTrack>> LoadAsync(CancellationToken token);
}

/// <summary>
/// Bouton panique (ANI-03) : arrêt propre de tout, puis playlist de secours (catégorie Secours) en boucle aléatoire sur le
/// lecteur A. Une étape qui échoue n'empêche jamais les suivantes. Tout se passe sur le thread UI, jamais dans le rendu audio.
/// </summary>
public sealed class PanicService(IPanicOutputs outputs, IBackupSource? source, Func<TimeSpan> stopFade, TimeProvider clock,
    Random? random = null) : ObservableObject, IDisposable
{
    /// <summary>Le lecteur n'affiche le titre de secours qu'un bloc audio après l'ordre : on laisse ce délai avant de conclure à une reprise.</summary>
    public static readonly TimeSpan TakeOverGrace = TimeSpan.FromSeconds(1);

    private readonly Random rng = random ?? Random.Shared;
    private readonly CancellationTokenSource lifetime = new();
    private List<BackupTrack> queue = [];
    private int index = -1;
    private CancellationTokenSource? advancing;
    private CancellationTokenSource? automaticStart;
    private Task? automaticTrigger;
    private long? mismatchSince;

    public PanicPhase Phase { get; private set => SetProperty(ref field, value); }
    public string Status { get; private set => SetProperty(ref field, value); } = "";
    public BackupTrack? Current { get; private set; }

    public async Task TriggerAsync(CancellationToken token = default)
    {
        if (Phase == PanicPhase.Silencing && automaticTrigger is { } pending)
        {
            automaticStart?.Cancel();
            await pending;
        }
        await StartBackupAsync(null, token);
    }

    internal async Task TriggerForSilenceAsync(Func<bool> stillSilent, CancellationToken token)
    {
        if (Phase != PanicPhase.Idle)
            return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(token);
        automaticStart = operation;
        try
        {
            automaticTrigger = StartBackupAsync(stillSilent, operation.Token);
            await automaticTrigger;
        }
        finally
        {
            automaticStart = null;
            automaticTrigger = null;
        }
    }

    private async Task StartBackupAsync(Func<bool>? stillSilent, CancellationToken token)
    {
        if (Phase != PanicPhase.Idle || stillSilent?.Invoke() == false)
            return;
        Phase = PanicPhase.Silencing;
        Status = "";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        try
        {
            if (stillSilent is null)
                SilenceEverything();
            IReadOnlyList<BackupTrack> tracks = [];
            if (source is not null)
            {
                try { tracks = await source.LoadAsync(linked.Token); }
                catch (Exception ex) when (ex is not OperationCanceledException) { LogFailure("charger la playlist", ex); }
            }
            queue = [.. tracks.OrderBy(_ => rng.Next())];
            index = -1;
            Current = null;
            if (stillSilent?.Invoke() == false)
                throw new OperationCanceledException();
            if (queue.Count > 0 && await StartNextAsync(linked.Token, stillSilent))
            {
                if (stillSilent is not null)
                    Attempt("désarmer le conducteur", outputs.DisarmRundown);
                Phase = PanicPhase.Backup;
                return;
            }
            if (stillSilent is null)
                Attempt("arrêter le lecteur A", () => outputs.FadeStop(PlayerId.DeckA, stopFade()));
            Status = queue.Count == 0 ? PanicText.NoBackup : PanicText.BackupFailed;
            Phase = PanicPhase.Idle;
        }
        catch (OperationCanceledException)
        {
            Phase = PanicPhase.Idle;
        }
    }

    /// <summary>À appeler régulièrement depuis le thread UI : enchaîne les titres de secours ou constate la reprise en main.</summary>
    public void Tick()
    {
        if (Phase != PanicPhase.Backup || advancing is not null || Current is not { } current)
            return;
        switch (outputs.DeckState(current))
        {
            case BackupDeckState.Playing:
                mismatchSince = null;
                break;
            case BackupDeckState.Finished:
                mismatchSince = null;
                advancing = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                _ = AdvanceAsync(advancing);
                break;
            case BackupDeckState.TakenOver:
                mismatchSince ??= clock.GetTimestamp();
                if (clock.GetElapsedTime(mismatchSince.Value) >= TakeOverGrace)
                    Dismiss();
                break;
        }
    }

    /// <summary>Fin du secours demandée par l'animateur : fondu sur le lecteur A.</summary>
    public void StopBackup()
    {
        if (Phase != PanicPhase.Backup)
            return;
        advancing?.Cancel();
        Attempt("arrêter le secours", () => outputs.FadeStop(PlayerId.DeckA, stopFade()));
        Dismiss();
    }

    /// <summary>Met fin au secours sans toucher à l'audio (l'animateur a déjà arrêté ou repris le lecteur A).</summary>
    public void Dismiss()
    {
        if (Phase == PanicPhase.Silencing)
        {
            automaticStart?.Cancel();
            return;
        }
        advancing?.Cancel();
        Phase = PanicPhase.Idle;
        Status = "";
        Current = null;
        queue = [];
        mismatchSince = null;
        OnPropertyChanged(nameof(Current));
    }

    private void SilenceEverything()
    {
        var fade = stopFade();
        Attempt("désarmer le conducteur", outputs.DisarmRundown);
        Attempt("annuler l'appui cart wall", outputs.CancelCartWallPress);
        Attempt("arrêter le lecteur B", () => outputs.FadeStop(PlayerId.DeckB, fade));
        foreach (var lane in new[] { PlayerId.WallA, PlayerId.WallB, PlayerId.WallC, PlayerId.WallD })
            Attempt("arrêter une voie du cart wall", () => outputs.FadeStop(lane, fade));
        for (var cartridge = PlayerId.Cartridge1; cartridge <= PlayerId.Cartridge8; cartridge++)
        {
            var id = cartridge;
            Attempt("mettre une cartouche en pause", () => outputs.Pause(id));
        }
    }

    private async Task AdvanceAsync(CancellationTokenSource operation)
    {
        try
        {
            if (!await StartNextAsync(operation.Token) && Phase == PanicPhase.Backup && !operation.IsCancellationRequested)
            {
                Dismiss();
                Status = PanicText.BackupFailed;
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            advancing = null;
            operation.Dispose();
        }
    }

    /// <summary>Lance le titre suivant ; un fichier illisible est sauté. Faux si aucun n'a pu démarrer.</summary>
    private async Task<bool> StartNextAsync(CancellationToken token, Func<bool>? canPlay = null)
    {
        for (int attempt = 0; attempt < queue.Count; attempt++)
        {
            index = (index + 1) % queue.Count;
            var track = queue[index];
            try
            {
                token.ThrowIfCancellationRequested();
                if (canPlay?.Invoke() == false)
                    throw new OperationCanceledException();
                await outputs.PlayBackupAsync(track, stopFade(), token, canPlay);
                token.ThrowIfCancellationRequested();
                Current = track;
                mismatchSince = null;
                Status = string.Format(PanicText.BackupPlaying, string.IsNullOrWhiteSpace(track.Artist)
                    ? track.Title : $"{track.Artist} - {track.Title}");
                OnPropertyChanged(nameof(Current));
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailure("lire un titre de secours", ex);
            }
        }
        return false;
    }

    private static void Attempt(string step, Action action)
    {
        try { action(); }
        catch (Exception ex) { LogFailure(step, ex); }
    }

    private static void LogFailure(string step, Exception ex) =>
        Log.Warning("Panique : échec pour {Step} ({ErrorType})", step, ex.GetType().Name);

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
    }
}

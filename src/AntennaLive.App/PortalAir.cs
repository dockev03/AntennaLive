using System.IO;
using System.Text.Json;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>
/// À qui sont les écrans publicitaires (POR-16, ADR-91). Le studio n'en lance que si l'antenne est prise, si le portail a
/// accusé cette prise (204 sur <c>live: true</c>) et si un plan a été demandé puis reçu ensuite. Ce droit vaut pendant toute
/// une coupure, redémarrage compris ; rendre l'antenne le retire aussitôt, sans attendre le portail.
/// </summary>
internal sealed class PortalAir(PortalPlanStore store, TimeProvider time, ILogger logger)
{
    /// <summary>Un arrêt brutal plus ancien vaut antenne rendue.</summary>
    internal static readonly TimeSpan ResumeLimit = TimeSpan.FromMinutes(10);
    /// <summary>Le plan est relu plus souvent pendant ce temps après l'accusé.</summary>
    internal static readonly TimeSpan WatchPeriod = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SeenInterval = TimeSpan.FromSeconds(30);

    private readonly object gate = new();
    private Task writes = Task.CompletedTask;
    private bool taken;
    private bool acknowledged;
    private bool confirmed;
    private bool saved = true;
    private int take;
    private DateTimeOffset watchUntil;
    private DateTimeOffset nextSeen;

    /// <summary>Antenne prise par l'animateur, ou reprise après un arrêt brutal.</summary>
    public bool IsTaken { get { lock (gate) return taken; } }

    /// <summary>Les écrans <c>studio</c> du dernier plan peuvent partir.</summary>
    public bool CanLaunch { get { lock (gate) return taken && confirmed; } }

    /// <summary>Prise d'antenne retrouvée au démarrage : à annoncer à l'animateur.</summary>
    public bool Resumed { get; private set; }

    /// <summary>Numéro de la prise en cours, à lire avant l'état qui l'annonce.</summary>
    public int Take { get { lock (gate) return take; } }

    public bool IsWatching { get { lock (gate) return taken && time.GetUtcNow() < watchUntil; } }

    /// <summary>À appeler avant le premier état : sans cela, il annoncerait une antenne rendue.</summary>
    public async Task LoadAsync(CancellationToken token)
    {
        PortalAirRecord? record = null;
        try
        {
            record = await store.LoadAirAsync(token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : prise d'antenne gardée illisible ({ErrorType})", error.GetType().Name);
        }
        if (record is not { Taken: true })
            return;
        lock (gate)
        {
            var age = time.GetUtcNow() - record.SeenAt;
            if (age.Duration() < ResumeLimit)
            {
                taken = Resumed = true;
                acknowledged = record.Acknowledged;
                confirmed = record.Confirmed;
                take++;
            }
            Save();
        }
        logger.LogInformation("Portail : antenne {State} après un arrêt brutal", IsTaken ? "reprise" : "considérée rendue");
    }

    /// <summary>Prise ou rendu par l'animateur. Une antenne déjà reprise garde ses droits.</summary>
    public void Set(bool live)
    {
        lock (gate)
        {
            if (taken == live)
                return;
            taken = live;
            acknowledged = confirmed = Resumed = false;
            if (live)
                take++;
            Save();
        }
    }

    /// <summary>Le portail a accusé <c>live: true</c> pour cette prise. Vrai la première fois : le plan est à relire.</summary>
    public bool Acknowledge(int number)
    {
        lock (gate)
        {
            if (!taken || acknowledged || number != take)
                return false;
            acknowledged = true;
            watchUntil = time.GetUtcNow() + WatchPeriod;
            Save();
            return true;
        }
    }

    /// <summary>À lire avant de demander le plan : nul tant que la prise n'est pas accusée.</summary>
    public int? PlanRequested()
    {
        lock (gate)
            return taken && acknowledged ? take : null;
    }

    /// <summary>Plan reçu, ou confirmé inchangé, pour une demande faite après l'accusé.</summary>
    public void PlanReceived(int? number)
    {
        lock (gate)
        {
            if (confirmed || !taken || number != take)
                return;
            confirmed = true;
            Save();
        }
    }

    /// <summary>Autre station ou dissociation : il faut un nouvel accusé.</summary>
    public void Forget()
    {
        lock (gate)
        {
            if (!acknowledged && !confirmed)
                return;
            acknowledged = confirmed = false;
            Save();
        }
    }

    /// <summary>Le studio tourne : un arrêt brutal sera daté de là.</summary>
    public void Seen()
    {
        lock (gate)
        {
            if (taken && time.GetUtcNow() >= nextSeen)
                Save();
        }
    }

    /// <summary>
    /// Attend que le dernier changement soit sur disque. Faux s'il n'a pas pu l'être : <c>live: false</c> ne doit pas partir,
    /// un redémarrage retrouverait des écrans déjà rendus au H24.
    /// </summary>
    public async Task<bool> FlushAsync(CancellationToken token)
    {
        Task pending;
        lock (gate)
        {
            if (!saved && writes.IsCompleted)
                Save();
            pending = writes;
        }
        await pending.WaitAsync(token).ConfigureAwait(false);
        lock (gate)
            return saved;
    }

    // Écritures à la suite, hors du fil appelant. Toujours appelé sous le verrou.
    private void Save()
    {
        var now = time.GetUtcNow();
        nextSeen = now + SeenInterval;
        saved = false;
        writes = WriteAsync(writes, new(taken, acknowledged, confirmed, now));
    }

    private async Task WriteAsync(Task previous, PortalAirRecord record)
    {
        await previous.ConfigureAwait(false);
        bool written = false;
        try
        {
            await Task.Run(() => store.SaveAirAsync(record, CancellationToken.None)).ConfigureAwait(false);
            written = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Portail : prise d'antenne non gardée ({ErrorType})", error.GetType().Name);
        }
        lock (gate)
            saved = written && record == new PortalAirRecord(taken, acknowledged, confirmed, record.SeenAt);
    }
}

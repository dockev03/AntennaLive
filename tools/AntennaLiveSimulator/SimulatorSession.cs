using System.Net;
using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.Tools.FakeStudio;

/// <summary>
/// Liaison du faux direct avec OnAir-Desk : envoi à chaque changement puis toutes les 15 s, passages du conducteur
/// renvoyés avec le même identifiant tant qu'ils ne sont pas acceptés. Le jeton n'apparaît dans aucun message.
/// </summary>
public sealed class SimulatorSession
{
    public static readonly TimeSpan Refresh = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly IOnAirDeskTransport transport;
    private readonly IOnAirDeskRundownTransport rundowns;
    private readonly IOnAirDeskCatalogTransport catalogs;
    private readonly Uri endpoint;
    private readonly string token;
    private readonly TimeProvider time;
    private readonly Action<string> write;
    private readonly Queue<OnAirDeskPlay> plays = new();
    private bool dirty = true;
    private long lastSent;
    private long silentSince;
    private TimeSpan silence;

    public SimulatorSession(IOnAirDeskTransport transport, IOnAirDeskRundownTransport rundowns,
        IOnAirDeskCatalogTransport catalogs, Uri endpoint, string token, TimeProvider time, Action<string> write)
    {
        this.transport = transport;
        this.rundowns = rundowns;
        this.catalogs = catalogs;
        this.endpoint = endpoint;
        this.token = token;
        this.time = time;
        this.write = write;
        Broadcast = new SimulatedBroadcast(time);
        Broadcast.Started += (track, at) =>
        {
            if (track.Origin is { } origin)
                plays.Enqueue(new(Guid.NewGuid(), origin.RundownId, origin.ItemId, at));
        };
    }

    public SimulatedBroadcast Broadcast { get; }

    /// <summary>Au moins un envoi refusé ou sans réponse depuis le démarrage : un scénario sort alors en erreur.</summary>
    public bool Failed { get; private set; }

    public int PendingPlays => plays.Count;

    public bool Silent => silence > TimeSpan.Zero && time.GetElapsedTime(silentSince) < silence;

    /// <summary>Coupe simulée : plus aucun envoi pendant la durée, puis l'état courant repart en entier.</summary>
    public void Silence(TimeSpan duration)
    {
        silence = duration;
        silentSince = time.GetTimestamp();
        dirty = true;
    }

    public void Changed() => dirty = true;

    public async Task TickAsync(CancellationToken cancellationToken)
    {
        dirty |= Broadcast.Advance();
        if (Silent)
            return;
        if (dirty || time.GetElapsedTime(lastSent) >= Refresh)
        {
            long now = time.GetTimestamp();
            var state = Broadcast.Snapshot();
            bool sent = await AttemptAsync(token => transport.SendAsync(endpoint, this.token, state, token),
                cancellationToken).ConfigureAwait(false);
            if (!sent)
                Fail(SimulatorText.SendRefused);
            // Un échec ne relance pas à chaque seconde : le prochain essai suit le rythme normal ou un changement.
            dirty = false;
            lastSent = now;
        }
        await SendPlaysAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> LoadRundownAsync(CancellationToken cancellationToken)
    {
        var rundown = await AttemptAsync(stop => rundowns.ReadRundownAsync(endpoint, token, stop), cancellationToken)
            .ConfigureAwait(false);
        string authority = endpoint.GetLeftPart(UriPartial.Authority);
        var tracks = rundown?.Items.Where(item => item.Kind == "audio")
            .Select(item => new SimulatedTrack(item.Title, item.Artist ?? "", TimeSpan.FromMilliseconds(item.DurationMs),
                Origin: new(authority, rundown.Id, item.Id)))
            .ToList();
        if (tracks is not { Count: > 0 })
        {
            Fail(SimulatorText.NoRundown);
            return false;
        }
        Broadcast.Load(tracks);
        AudioLines = tracks.Count;
        dirty = true;
        write(string.Format(SimulatorText.RundownLoaded, rundown!.Name, tracks.Count));
        return true;
    }

    /// <summary>Lignes audio du dernier conducteur chargé.</summary>
    public int AudioLines { get; private set; }

    /// <summary>Remplace le catalogue publié sur OnAir-Desk : uniquement à la demande, jamais dans un scénario.</summary>
    public async Task PublishCatalogAsync(CancellationToken cancellationToken)
    {
        var media = SimulatedBroadcast.Demo.Select((track, i) => new MediaItem(i + 1, "", track.Title,
            track.Artist.Length > 0 ? track.Artist : null, null, 2000, null, track.Duration.Ticks, null)
        { Tags = ["simulateur"] }).ToList();
        var body = OnAirDeskCatalog.Encode(media, cancellationToken);
        var status = await AttemptAsync(stop => catalogs.PublishCatalogAsync(endpoint, token, body, stop), cancellationToken)
            .ConfigureAwait(false);
        if (status == HttpStatusCode.NoContent)
            write(string.Format(SimulatorText.CatalogSent, media.Count));
        else
            Fail(SimulatorText.CatalogRefused);
    }

    private async Task SendPlaysAsync(CancellationToken cancellationToken)
    {
        while (plays.TryPeek(out var play))
        {
            var result = await AttemptAsync<OnAirDeskPlayResult?>(
                async stop => await rundowns.SendPlayAsync(endpoint, token, play, stop).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);
            if (result is null or OnAirDeskPlayResult.Retry)
            {
                Fail(SimulatorText.PlayPending);
                return;
            }
            plays.Dequeue();
            if (result == OnAirDeskPlayResult.Accepted)
                write(string.Format(SimulatorText.PlayAccepted, play.ItemId));
            else
                Fail(string.Format(SimulatorText.PlayRefused, play.ItemId, result));
        }
    }

    private void Fail(string message)
    {
        Failed = true;
        write(message);
    }

    private async Task<T?> AttemptAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            return await action(linked.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            error is HttpRequestException or OperationCanceledException or JsonException or InvalidDataException)
        {
            // Le type seul : un message d'erreur pourrait contenir l'adresse ou un en-tête.
            write(string.Format(SimulatorText.Error, error.GetType().Name));
            return default;
        }
    }
}

using System.IO;
using System.Net;
using System.Security.Cryptography;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum OnAirDeskCatalogStatus { Off, Pending, Published, Offline, Unsupported, Refused, OutOfBounds, PublishedWithoutNotes }

internal sealed class OnAirDeskCatalogSync(MediaRepository media, MediaNoteRepository notes,
    IntegrationPreferences preferences,
    IOnAirDeskCatalogTransport transport, TimeProvider time, ILogger<OnAirDeskCatalogSync> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Refresh = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private IntegrationSettings? lastSettings;
    private byte[]? lastDigest;
    private long lastAccepted;
    private int status;
    public OnAirDeskCatalogStatus Status => (OnAirDeskCatalogStatus)Volatile.Read(ref status);
    public event Action? StatusChanged;

    internal async Task SynchronizeAsync(CancellationToken token)
    {
        var settings = preferences.Current;
        if (settings is not { OnAirDeskEnabled: true, PublishOnAirDeskCatalog: true, Endpoint: { } endpoint })
        {
            lastSettings = null;
            lastDigest = null;
            SetStatus(OnAirDeskCatalogStatus.Off);
            return;
        }
        if (!ReferenceEquals(lastSettings, settings))
        {
            lastSettings = settings;
            lastDigest = null;
            SetStatus(OnAirDeskCatalogStatus.Pending);
        }

        try
        {
            // Les notes ne partent que sur demande, vers un serveur qui annonce la version 2 (ADR-81).
            int version = 1;
            if (settings.ShareOnAirDeskNotes)
            {
                var hello = await AttemptAsync(settings,
                    cancel => transport.ReadCatalogVersionAsync(endpoint, preferences.ReadToken(settings), cancel), token)
                    .ConfigureAwait(false);
                if (!ReferenceEquals(settings, preferences.Current))
                    return;
                if (hello.Status != HttpStatusCode.OK)
                {
                    SetStatus(Failure(hello.Status));
                    return;
                }
                version = hello.Version;
            }
            var published = settings.ShareOnAirDeskNotes && version < 2
                ? OnAirDeskCatalogStatus.PublishedWithoutNotes : OnAirDeskCatalogStatus.Published;

            var items = await media.ListByIdAsync(OnAirDeskCatalog.MaxTracks + 1, token).ConfigureAwait(false);
            var texts = settings.ShareOnAirDeskNotes && version >= 2
                ? await notes.ListAsync(token).ConfigureAwait(false) : null;
            var body = OnAirDeskCatalog.Encode(items, token, texts);
            byte[] digest = SHA256.HashData(body.Span);
            if (Status == published && lastDigest is not null &&
                digest.AsSpan().SequenceEqual(lastDigest) && time.GetElapsedTime(lastAccepted) < Refresh)
                return;
            if (!ReferenceEquals(settings, preferences.Current))
                return;

            var response = await AttemptAsync(settings,
                cancel => transport.PublishCatalogAsync(endpoint, preferences.ReadToken(settings), body, cancel), token)
                .ConfigureAwait(false);
            if (!ReferenceEquals(settings, preferences.Current))
                return;

            if (response == HttpStatusCode.NoContent)
            {
                lastDigest = digest;
                lastAccepted = time.GetTimestamp();
            }
            SetStatus(response == HttpStatusCode.NoContent ? published : Failure(response));
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            if (ReferenceEquals(settings, preferences.Current))
                SetStatus(error is InvalidDataException ? OnAirDeskCatalogStatus.OutOfBounds : OnAirDeskCatalogStatus.Offline);
        }
    }

    /// <summary>Requête bornée dans le temps, abandonnée si les réglages changent.</summary>
    private async Task<T> AttemptAsync<T>(IntegrationSettings settings, Func<CancellationToken, Task<T>> send,
        CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        void CancelIfSettingsChanged()
        {
            try { attempt.Cancel(); }
            catch (ObjectDisposedException) { } // The settings event may already be in flight after unsubscribing.
        }
        preferences.Changed += CancelIfSettingsChanged;
        try
        {
            if (!ReferenceEquals(settings, preferences.Current))
                attempt.Cancel();
            attempt.Token.ThrowIfCancellationRequested();
            return await send(attempt.Token).ConfigureAwait(false);
        }
        finally { preferences.Changed -= CancelIfSettingsChanged; }
    }

    private static OnAirDeskCatalogStatus Failure(HttpStatusCode response) => response switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed => OnAirDeskCatalogStatus.Unsupported,
        HttpStatusCode.RequestEntityTooLarge => OnAirDeskCatalogStatus.OutOfBounds,
        HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => OnAirDeskCatalogStatus.Refused,
        _ => OnAirDeskCatalogStatus.Offline
    };

    private void SetStatus(OnAirDeskCatalogStatus value)
    {
        if (Interlocked.Exchange(ref status, (int)value) == (int)value)
            return;
        if (value is not (OnAirDeskCatalogStatus.Off or OnAirDeskCatalogStatus.Pending or OnAirDeskCatalogStatus.Published))
            logger.LogWarning("OnAir-Desk : publication du catalogue en attente ({Status})", value);
        StatusChanged?.Invoke();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        do
        {
            await SynchronizeAsync(stoppingToken).ConfigureAwait(false);
            await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
        } while (!stoppingToken.IsCancellationRequested);
    }
}

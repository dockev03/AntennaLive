using System.IO;
using System.Net;
using System.Security.Cryptography;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum OnAirDeskCatalogStatus { Off, Pending, Published, Offline, Unsupported, Refused, OutOfBounds }

internal sealed class OnAirDeskCatalogSync(MediaRepository media, IntegrationPreferences preferences,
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
            var items = await media.ListByIdAsync(OnAirDeskCatalog.MaxTracks + 1, token).ConfigureAwait(false);
            var body = OnAirDeskCatalog.Encode(items, token);
            byte[] digest = SHA256.HashData(body.Span);
            if (Status == OnAirDeskCatalogStatus.Published && lastDigest is not null &&
                digest.AsSpan().SequenceEqual(lastDigest) && time.GetElapsedTime(lastAccepted) < Refresh)
                return;
            if (!ReferenceEquals(settings, preferences.Current))
                return;

            using var timeout = new CancellationTokenSource(Timeout, time);
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
            void CancelIfSettingsChanged()
            {
                try { attempt.Cancel(); }
                catch (ObjectDisposedException) { } // The settings event may already be in flight after unsubscribing.
            }
            preferences.Changed += CancelIfSettingsChanged;
            HttpStatusCode response;
            try
            {
                if (!ReferenceEquals(settings, preferences.Current))
                    return;
                response = await transport.PublishCatalogAsync(endpoint, preferences.ReadToken(settings), body,
                    attempt.Token).ConfigureAwait(false);
            }
            finally { preferences.Changed -= CancelIfSettingsChanged; }
            if (!ReferenceEquals(settings, preferences.Current))
                return;

            if (response == HttpStatusCode.NoContent)
            {
                lastDigest = digest;
                lastAccepted = time.GetTimestamp();
            }
            SetStatus(response switch
            {
                HttpStatusCode.NoContent => OnAirDeskCatalogStatus.Published,
                HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed => OnAirDeskCatalogStatus.Unsupported,
                HttpStatusCode.RequestEntityTooLarge => OnAirDeskCatalogStatus.OutOfBounds,
                HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => OnAirDeskCatalogStatus.Refused,
                _ => OnAirDeskCatalogStatus.Offline
            });
        }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            if (ReferenceEquals(settings, preferences.Current))
                SetStatus(error is InvalidDataException ? OnAirDeskCatalogStatus.OutOfBounds : OnAirDeskCatalogStatus.Offline);
        }
    }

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

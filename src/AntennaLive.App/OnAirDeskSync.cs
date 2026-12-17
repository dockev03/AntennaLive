using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum OnAirDeskStatus { Disabled, Pending, Connecting, Connected, Offline, InvalidSettings }

internal sealed class OnAirDeskSync(IntegrationPreferences preferences, TimeProvider time,
    ILogger<OnAirDeskSync> logger, IOnAirDeskTransport? transport = null) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Renvoi de l'état complet même inchangé (OAD-05) : OnAir-Desk recale le temps restant et retrouve l'affichage
    /// après un redémarrage qu'une simple sonde ne verrait pas. Le contrat demande 10 à 30 s.
    /// </summary>
    internal static readonly TimeSpan Refresh = TimeSpan.FromSeconds(15);
    private StudioState latest = new(null, null, null);
    private IntegrationSettings? lastConfiguration;
    private StudioState? lastDelivered;
    private DateTimeOffset lastSent;
    private int status;

    public OnAirDeskStatus Status => (OnAirDeskStatus)Volatile.Read(ref status);
    public event Action? StatusChanged;

    // Called outside the audio callback by the studio state publisher.
    public void Publish(StudioState state) => Volatile.Write(ref latest, state);

    // Used by the worker and directly by deterministic state-machine tests.
    internal async Task SynchronizeAsync(CancellationToken cancellationToken)
    {
        var settings = preferences.Current;
        if (!ReferenceEquals(lastConfiguration, settings))
        {
            lastConfiguration = settings;
            lastDelivered = null;
        }
        if (preferences.LoadFailed)
        {
            SetStatus(OnAirDeskStatus.InvalidSettings);
            return;
        }
        if (!settings.OnAirDeskEnabled)
        {
            SetStatus(OnAirDeskStatus.Disabled);
            return;
        }
        if (transport is null)
        {
            SetStatus(OnAirDeskStatus.Pending);
            return;
        }

        if (Status is not (OnAirDeskStatus.Connected or OnAirDeskStatus.Offline))
            SetStatus(OnAirDeskStatus.Connecting);

        var state = Volatile.Read(ref latest);
        var now = time.GetUtcNow();
        bool send = lastDelivered != state || now - lastSent >= Refresh;
        using var timeout = new CancellationTokenSource(Timeout, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            var credential = preferences.ReadToken(settings);
            bool delivered = send
                ? await transport.SendAsync(settings.Endpoint!, credential, state, attempt.Token).ConfigureAwait(false)
                : await transport.ProbeAsync(settings.Endpoint!, credential, attempt.Token).ConfigureAwait(false);
            if (!ReferenceEquals(settings, preferences.Current))
                return;
            lastDelivered = delivered ? state : null;
            if (delivered && send)
                lastSent = now;
            SetStatus(delivered ? OnAirDeskStatus.Connected : OnAirDeskStatus.Offline);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            lastDelivered = null;
            if (ReferenceEquals(settings, preferences.Current))
            {
                if (Status != OnAirDeskStatus.Offline)
                    logger.LogWarning("OnAir-Desk : {ErrorType}", error.GetType().Name);
                SetStatus(OnAirDeskStatus.Offline);
            }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await SynchronizeAsync(stoppingToken).ConfigureAwait(false);
            await Task.Delay(Interval, time, stoppingToken).ConfigureAwait(false);
        }
    }

    private void SetStatus(OnAirDeskStatus updated)
    {
        if (Interlocked.Exchange(ref status, (int)updated) != (int)updated)
            StatusChanged?.Invoke();
    }
}

using AntennaLive.Integrations.Webhooks;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>
/// Pont entre les événements du studio et les webhooks. Aucun appel ne bloque : les envois partent hors du rendu audio et
/// de l'interface, et une panne d'une cible n'a aucune incidence sur l'antenne.
/// </summary>
internal sealed class WebhookService : IDisposable
{
    private readonly WebhookPreferences preferences;
    private readonly TimeProvider time;
    private readonly WebhookDispatcher dispatcher;
    private readonly Lock gate = new();
    private MicState? lastKnown;
    private volatile bool suspended;

    /// <summary>
    /// Répétition (CON-26) : aucun événement ne part (titre, micro, direct). Le repère du micro reste celui d'avant, si bien
    /// que <see cref="MicChanged"/> rappelé à la reprise déclenche la vraie transition s'il y en a une.
    /// </summary>
    public bool Suspended
    {
        get => suspended;
        set => suspended = value;
    }

    public WebhookService(WebhookPreferences preferences, TimeProvider time, ILogger<WebhookService> logger,
        WebhookDispatcher? dispatcher = null)
    {
        this.preferences = preferences;
        this.time = time;
        this.dispatcher = dispatcher ?? new WebhookDispatcher(preferences.Resolve, message => logger.LogInformation("{Message}", message), time);
    }

    /// <summary>
    /// Appelé à chaque changement du micro. Seules les transitions entre « ouvert » et « fermé » déclenchent un événement :
    /// un état inconnu (console perdue) est ignoré, jamais pris pour une fermeture, et le premier état connu sert de repère.
    /// </summary>
    public void MicChanged(MicState state)
    {
        if (suspended)
            return;
        WebhookEvent? raised = null;
        lock (gate)
        {
            if (state is not (MicState.Open or MicState.Closed))
                return;
            if (lastKnown is { } before && before != state)
                raised = state == MicState.Open ? WebhookEvent.MicOn : WebhookEvent.MicOff;
            lastKnown = state;
        }
        if (raised is { } webhookEvent)
            dispatcher.Dispatch(new WebhookPayload(webhookEvent, time.GetUtcNow()));
    }

    public void TrackStarted(string title, string? artist)
    {
        if (!suspended)
            dispatcher.Dispatch(new WebhookPayload(WebhookEvent.TrackStarted, time.GetUtcNow(), title, artist ?? ""));
    }

    public void LiveChanged(bool live)
    {
        if (!suspended)
            dispatcher.Dispatch(new WebhookPayload(WebhookEvent.LiveChanged, time.GetUtcNow(), Live: live));
    }

    /// <summary>Envoie une règle enregistrée avec des valeurs d'exemple (bouton Tester).</summary>
    public Task<WebhookResult> TestAsync(StoredWebhook stored, CancellationToken token) =>
        dispatcher.SendAsync(preferences.Resolve(stored),
            new WebhookPayload(stored.Event, time.GetUtcNow(), WebhookText.SampleTitle, WebhookText.SampleArtist, stored.Event == WebhookEvent.LiveChanged ? true : null), token);

    public void Dispose() => dispatcher.Dispose();
}

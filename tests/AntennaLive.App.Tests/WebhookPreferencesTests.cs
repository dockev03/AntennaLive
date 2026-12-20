using System.Net;
using AntennaLive.Integrations.Webhooks;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class WebhookPreferencesTests
{
    private static WebhookEdit Edit(Guid id, string url = "http://192.168.1.50/hook", HeaderEdit[]? headers = null) =>
        new(id, " Voyant porte ", true, WebhookEvent.MicOn, "POST", url, """{"e":"{{event}}"}""", headers ?? []);

    [Fact]
    public async Task HeaderValuesAreStoredEncryptedAndKeptWhenTheFieldIsLeftEmpty()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var protector = new SecretProtector();
        var preferences = new WebhookPreferences(studio.Settings, protector);
        var id = Guid.NewGuid();
        const string secret = "cle-tres-secrete";

        Assert.True(await preferences.SaveAsync([Edit(id, headers: [new HeaderEdit("X-Api-Key", secret)])], default));

        string stored = (await studio.Settings.GetAsync(WebhookPreferences.Key, default))!;
        Assert.DoesNotContain(secret, stored);
        Assert.Contains("X-Api-Key", stored);
        Assert.Equal("Voyant porte", preferences.Current.Single().Name);

        Assert.True(await preferences.SaveAsync([Edit(id, headers: [new HeaderEdit("X-Api-Key", "")])], default));
        var resolved = Assert.Single(preferences.Resolve());
        Assert.Equal(secret, Assert.Single(resolved.Headers).Value);

        var reloaded = new WebhookPreferences(studio.Settings, protector);
        await reloaded.LoadAsync(default);
        Assert.False(reloaded.LoadFailed);
        Assert.Equal(secret, Assert.Single(Assert.Single(reloaded.Resolve()).Headers).Value);
    }

    [Fact]
    public async Task InvalidEditsAreRefusedAndNothingIsChanged()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new WebhookPreferences(studio.Settings, new SecretProtector());
        var id = Guid.NewGuid();
        Assert.True(await preferences.SaveAsync([Edit(id)], default));

        Assert.False(await preferences.SaveAsync([Edit(id, "https://8.8.8.8/hook")], default));
        Assert.False(await preferences.SaveAsync([Edit(id, "pas une adresse")], default));
        Assert.False(await preferences.SaveAsync([Edit(id, headers: [new HeaderEdit("X-Api-Key", "")])], default)); // Nouvel en-tête sans valeur.
        Assert.False(await preferences.SaveAsync([Edit(id, headers: [new HeaderEdit("Host", "x")])], default));
        Assert.False(await preferences.SaveAsync([Edit(id) with { Name = "  " }], default));
        Assert.False(await preferences.SaveAsync([Edit(id), Edit(id)], default));
        Assert.Equal("http://192.168.1.50/hook", Assert.Single(preferences.Current).Url);
    }

    [Fact]
    public async Task UnreadableStoredListDisablesWebhooksWithoutFailingStartup()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        await studio.Settings.SetAsync(WebhookPreferences.Key, """[{"Id":"00000000-0000-0000-0000-000000000000"}]""", default);
        var preferences = new WebhookPreferences(studio.Settings, new SecretProtector());

        await preferences.LoadAsync(default);

        Assert.True(preferences.LoadFailed);
        Assert.Empty(preferences.Resolve());
    }

    [Fact]
    public async Task MicrophoneEventsFireOnlyOnKnownTransitionsAfterTheFirstKnownState()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new WebhookPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(
        [
            Edit(Guid.NewGuid()),
            Edit(Guid.NewGuid()) with { Event = WebhookEvent.MicOff, Name = "Fermeture" }
        ], default));
        var seen = new List<string>();
        using var dispatcher = new WebhookDispatcher(preferences.Resolve, _ => { }, TimeProvider.System,
            new HttpClient(new Capture(seen)));
        using var service = new WebhookService(preferences, TimeProvider.System, NullLogger<WebhookService>.Instance, dispatcher);

        service.MicChanged(MicState.Unknown);   // Pas encore connu : ignoré.
        service.MicChanged(MicState.Open);      // Premier état connu : repère, aucun événement.
        service.MicChanged(MicState.Unknown);   // Console perdue : jamais pris pour une fermeture.
        service.MicChanged(MicState.Open);      // Retour au même état : rien.
        service.MicChanged(MicState.Closed);    // Vraie fermeture.
        service.MicChanged(MicState.Open);      // Vraie ouverture.
        await Settle(seen, 2);

        Assert.Equal(["mic.off", "mic.on"], seen.Order().ToArray());
    }

    [Fact]
    public async Task ASuspendedServiceSendsNothingAndKeepsTheMicrophoneBaseline()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new WebhookPreferences(studio.Settings, new SecretProtector());
        Assert.True(await preferences.SaveAsync(
        [
            Edit(Guid.NewGuid()),
            Edit(Guid.NewGuid()) with { Event = WebhookEvent.TrackStarted, Name = "Titre" },
            Edit(Guid.NewGuid()) with { Event = WebhookEvent.LiveChanged, Name = "Direct" }
        ], default));
        var seen = new List<string>();
        using var dispatcher = new WebhookDispatcher(preferences.Resolve, _ => { }, TimeProvider.System,
            new HttpClient(new Capture(seen)));
        using var service = new WebhookService(preferences, TimeProvider.System, NullLogger<WebhookService>.Instance, dispatcher);

        service.MicChanged(MicState.Closed); // Repère d'avant la répétition.
        service.Suspended = true;
        service.MicChanged(MicState.Open);
        service.TrackStarted("Titre", "Artiste");
        service.LiveChanged(true);
        await Settle(seen, 0);
        Assert.Empty(seen);

        service.Suspended = false;
        service.MicChanged(MicState.Open); // La vraie transition part à la reprise.
        service.TrackStarted("Titre", "Artiste");
        await Settle(seen, 2);
        Assert.Equal(["mic.on", "track.started"], seen.Order().ToArray());
    }

    private static async Task Settle(List<string> seen, int expected)
    {
        var limit = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < limit)
        {
            lock (seen)
                if (seen.Count >= expected)
                    break;
            await Task.Delay(10);
        }
        await Task.Delay(50); // Laisse arriver un envoi en trop, qui ferait échouer l'égalité.
    }

    private sealed class Capture(List<string> seen) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content!.ReadAsStringAsync(token);
            lock (seen)
                seen.Add(System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("e").GetString()!);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}

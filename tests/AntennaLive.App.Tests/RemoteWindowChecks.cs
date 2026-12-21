using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Remote;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Télécommande de bout en bout (ANI-10, ADR-76) : code affiché dans la vraie fenêtre, appairage et appui en HTTPS, son
/// dans le vrai moteur. Appelé par <see cref="RundownWindowTests"/> : WPF n'accepte qu'une application par processus.
/// </summary>
internal static class RemoteWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        await using var session = await RundownFileWindowChecks.Session.StartAsync(hide, studio, RundownMode.Assisted);
        await session.AddTrackAsync("Titre", 3);
        session.Window.AskRundownItem = (_, _) => ("Secret de préparation", TimeSpan.Zero);
        session.Click("RundownAddComment");

        var wall = new CartWallRepository(studio.Database);
        long page = (await wall.ListPagesAsync(default))[0].Id;
        await session.Media.SaveBatchAsync([studio.Media("Jingle", 5)], default);
        long media = (await session.Media.ListAsync(default)).Single(m => m.Title == "Jingle").Id;
        await wall.AssignAsync(page, 0, 0, media, default);

        var preferences = new RemotePreferences(studio.Settings, new SecretProtector());
        using var access = new RemoteAccess(new RemoteDeviceRepository(studio.Database), TimeProvider.System);
        var bridge = new RemoteStudioBridge(TimeProvider.System);
        using var service = new RemoteControlService(preferences, access, bridge, TimeProvider.System,
            NullLogger<RemoteControlService>.Instance);
        await service.StartAsync(default);
        session.Window.InitializeRemote(service, bridge, preferences, access);
        try
        {
            int port = FreePort();
            Assert.False(await preferences.SaveAsync(true, 80, default));
            Assert.True(await preferences.SaveAsync(true, port, default));
            await FaderStudio.UntilAsync(() => service.Status == RemoteStatus.Listening, "télécommande à l'écoute");
            string stored = (await studio.Settings.GetAsync(RemotePreferences.Key, default))!;
            Assert.DoesNotContain("PRIVATE", stored);
            string fingerprint = service.Fingerprint;

            var window = new RemoteWindow(service, preferences, access, wall);
            hide(window);
            window.Show();
            var pages = Assert.IsType<ComboBox>(window.FindName("PageBox"));
            await FaderStudio.UntilAsync(() => pages.SelectedIndex == 0, "pages listées");
            Descendants(window).Single(b => Equals(b.Content, RemoteText.ShowCode)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            string code = Assert.IsType<TextBlock>(window.FindName("CodeText")).Text;

            using var tablet = new HttpClient(new SocketsHttpHandler
            {
                UseProxy = false,
                SslOptions = { RemoteCertificateValidationCallback = (_, _, _, _) => true }
            })
            { BaseAddress = new Uri($"https://localhost:{port}") };
            tablet.DefaultRequestHeaders.Add("Origin", $"https://localhost:{port}");
            Assert.Equal(HttpStatusCode.NoContent, (await tablet.PostAsJsonAsync("/api/pair", new { code })).StatusCode);

            string json = "";
            for (int i = 0; i < 50 && !json.Contains("Jingle"); i++)
            {
                await Task.Delay(100);
                json = await tablet.GetStringAsync("/api/state");
            }
            Assert.Contains("Jingle", json);
            Assert.Contains("Titre", json);
            Assert.DoesNotContain("Secret", json);
            Assert.DoesNotContain(".wav", json);

            // Cart wall fermé : l'appui part quand même, puis la fenêtre s'ouvre et se referme sans couper le son.
            var response = await tablet.PostAsJsonAsync("/api/press", new { row = 0, column = 0, mediaId = media });
            Assert.Equal("done", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result").GetString());
            await studio.WhenAsync(PlayerId.WallA, PlayerState.Playing);
            var cartWall = session.Window.ShowCartWall();
            await Task.Delay(200);
            cartWall.Close();
            Assert.True(studio.IsPlaying(PlayerId.WallA));
            await tablet.PostAsJsonAsync("/api/stop", new { row = 0, column = 0, mediaId = media });
            await FaderStudio.UntilAsync(() => !studio.IsPlaying(PlayerId.WallA), "jingle arrêté");

            window.Close();
            await preferences.SaveAsync(false, port, default);
            await FaderStudio.UntilAsync(() => service.Status == RemoteStatus.Disabled, "télécommande coupée");
            await Assert.ThrowsAsync<HttpRequestException>(() => tablet.GetAsync("/"));

            // Même certificat au retour : la tablette ne redemande rien. Port pris : voyant seul.
            using var busy = new TcpListener(IPAddress.Any, 0);
            busy.ExclusiveAddressUse = true;
            busy.Start();
            await preferences.SaveAsync(true, ((IPEndPoint)busy.LocalEndpoint).Port, default);
            await FaderStudio.UntilAsync(() => service.Status == RemoteStatus.PortBusy, "port occupé signalé");
            await preferences.SaveAsync(true, port, default);
            await FaderStudio.UntilAsync(() => service.Status == RemoteStatus.Listening, "reprise");
            Assert.Equal(fingerprint, service.Fingerprint);
        }
        finally
        {
            await service.StopAsync(default);
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static IEnumerable<Button> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is Button button)
                yield return button;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }
}

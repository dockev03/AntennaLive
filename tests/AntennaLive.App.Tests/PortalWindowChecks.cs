using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Réglage du portail dans la vraie fenêtre (POR-01) : le XAML se charge, l'association passe par le bouton et le code est
/// effacé. Appelé par <see cref="RundownWindowTests"/>.
/// </summary>
internal static class PortalWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var folder = Directory.CreateTempSubdirectory("antennalive-portal-window-");
        var time = new ManualTime();
        var portal = new FakePortal(time) { ServerAhead = TimeSpan.FromMinutes(-6) };
        var preferences = new PortalPreferences(studio.Settings, new SecretProtector());
        using var client = new PortalClient(portal, time);
        using var service = new PortalService(preferences, client, new PortalPlanStore(folder.FullName),
            new PortalMediaCache(Path.Combine(folder.FullName, "media")), time, NullLogger<PortalService>.Instance);
        var queue = new PortalPlayRepository(studio.Database);
        using var journal = new AsRunService(studio.Players, new AsRunRepository(studio.Database),
            NullLogger<AsRunService>.Instance, queue);
        using var reporter = new PortalReporter(queue, journal, service, preferences, client, time,
            NullLogger<PortalReporter>.Instance);
        var window = new PortalWindow(service, preferences, reporter);
        try
        {
            hide(window);
            window.Show();
            var code = Assert.IsType<TextBox>(window.FindName("Code"));
            var state = Assert.IsType<TextBlock>(window.FindName("State"));
            Assert.Equal(PortalText.Off, state.Text);
            Assert.IsType<TextBox>(window.FindName("Address")).Text = "portail.example.test";
            code.Text = FakePortal.Code;
            var editor = Assert.IsType<StackPanel>(window.FindName("Editor"));
            var pair = editor.Children.OfType<StackPanel>().Last().Children.OfType<Button>().First();
            pair.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await FaderStudio.UntilAsync(() => preferences.Current.IsPaired && code.Text.Length == 0, "association");

            await service.SynchronizePlanAsync(default);
            await FaderStudio.UntilAsync(() => state.Text == PortalText.Clock, "alerte d'horloge affichée");
            Assert.NotEqual("", Assert.IsType<TextBlock>(window.FindName("Clock")).Text);
            Assert.True(Assert.IsType<Button>(window.FindName("Dissociate")).IsEnabled);

            // Un passage gardé pour une autre adresse ne part qu'après le bouton (POR-05).
            var elsewhere = Assert.IsType<StackPanel>(window.FindName("Elsewhere"));
            Assert.Equal(Visibility.Collapsed, elsewhere.Visibility);
            string id = Guid.NewGuid().ToString("D");
            await new AsRunRepository(studio.Database).AppendAsync([new(id, time.GetUtcNow().UtcTicks, "DeckA", null, null, null, "Spot", null)
            {
                Portal = new("https://ancien.example.test/", journal.Session, "deck_a", new(Guid.NewGuid(), Guid.NewGuid(), 0))
            }], default);
            await queue.ProgressAsync([new(id, 30_000, true)], default);
            await reporter.SynchronizeAsync(default);
            await FaderStudio.UntilAsync(() => elsewhere.Visibility == Visibility.Visible, "passages d'une autre adresse");
            Assert.Empty(portal.Plays);
            Assert.IsType<Button>(window.FindName("SendPlays")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await FaderStudio.UntilAsync(() => editor.IsEnabled, "confirmation enregistrée");
            await reporter.SynchronizeAsync(default);
            Assert.Single(portal.Plays);
            await FaderStudio.UntilAsync(() => elsewhere.Visibility == Visibility.Collapsed, "file vide");
        }
        finally
        {
            window.Close();
            folder.Delete(recursive: true);
        }
    }
}

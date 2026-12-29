using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;
using Session = AntennaLive.App.Tests.RundownFileWindowChecks.Session;

namespace AntennaLive.App.Tests;

/// <summary>Réglages réunis (PER-15) dans la vraie fenêtre. Appelé par <see cref="RundownWindowTests"/>.</summary>
internal static class SettingsWindowChecks
{
    private static readonly string[] Sections = ["Sound", "Routing", "Safety", "Links", "Display", "Access", "Maintenance"];

    public static async Task VerifyAsync(Action<Window> hide)
    {
        await SectionsAndReopeningAsync(hide);
        await UnreadableSettingsAsync(hide);
        await RoutingNeedsTheAdminCodeAsync(hide);
        await SimplifiedModeAsync(hide);
    }

    private static async Task SectionsAndReopeningAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.StartAsync(online: false);
        var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        var settings = session.Window.Settings;
        try
        {
            hide(settings);
            Assert.False(settings.IsVisible);
            Assert.Equal(SettingsText.Title, session.Find<Button>("SettingsButton").Content);
            session.Click("SettingsButton");
            Assert.True(settings.IsVisible);
            Assert.Same(session.Window, settings.Owner);

            // Une rubrique à la fois, toutes atteignables au doigt.
            Assert.Equal(Sections.Length, settings.Sections.Items.Count);
            foreach (var section in Sections)
            {
                var item = Find<ListBoxItem>(settings, section + "Item");
                item.IsSelected = true;
                settings.UpdateLayout();
                Assert.True(item.ActualHeight >= TouchTargets.Minimum, section);
                Assert.Equal([section], Sections.Where(name => Find<StackPanel>(settings, name + "Page").IsVisible));
            }

            // WPF impose le noir aux cases à cocher : illisible sur le thème sombre.
            foreach (var box in new[] { settings.LimiterEnabled, settings.BeatMixEnabled, settings.BeatMixBassSwap, settings.SilenceEnabled })
                Assert.Same(settings.FindResource("TextBrush"), box.Foreground);

            // Fermer masque la fenêtre ; une saisie abandonnée ne passe pas pour le réglage en vigueur.
            settings.LimiterCeiling.Text = "-9";
            settings.FadeIn.Text = "1234";
            settings.SilenceSeconds.Text = "42";
            settings.RundownOrangeSeconds.Text = "99";
            Pair(settings, 0).SelectedIndex = 5;
            Assert.Equal(Strings.Unsaved, settings.RoutingStatus.Text);
            settings.Close();
            Assert.False(settings.IsVisible);
            session.Click("SettingsButton");
            Assert.True(settings.IsVisible);
            Assert.Equal("-1", settings.LimiterCeiling.Text);
            Assert.Equal(studio.Players.DefaultFades.FadeIn.TotalMilliseconds.ToString("F0"), settings.FadeIn.Text);
            Assert.Equal("5", settings.SilenceSeconds.Text);
            Assert.Equal("10", settings.RundownOrangeSeconds.Text);
            Assert.Equal(studio.Players.Routing[PlayerId.DeckA] / 2, Pair(settings, 0).SelectedIndex);
            Assert.Equal("", settings.RoutingStatus.Text);

            // Fondus par défaut enregistrés, pris en compte par les lecteurs.
            settings.FadeIn.Text = "250";
            Click(settings.SaveFades);
            await FaderStudio.UntilAsync(() => settings.FadeStatus.Text == Strings.FadesSaved, "fondus enregistrés");
            Assert.Equal(TimeSpan.FromMilliseconds(250), studio.Players.DefaultFades.FadeIn);
        }
        finally
        {
            await session.DisposeAsync();
        }
        // Une fenêtre masquée oubliée empêcherait l'application de se terminer.
        Assert.DoesNotContain(settings, Application.Current.Windows.OfType<Window>());
    }

    private static async Task UnreadableSettingsAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.StartAsync(online: false);
        await studio.Settings.SetAsync(RoutingSettings.Key, "[1,1]", default);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        var settings = session.Window.Settings;
        hide(settings);
        var button = session.Find<Button>("SettingsButton");

        // La raison du blocage se lit sans ouvrir les réglages, et le bouton mène à la bonne rubrique.
        Assert.Equal(Strings.InvalidRouting, session.Find<TextBlock>("Error").Text);
        Assert.False(session.Find<Button>("Connect").IsEnabled);
        Assert.Equal(SettingsText.TitleWarning, button.Content);
        session.Click("SettingsButton");
        Assert.True(settings.RoutingPage.IsVisible);
        Assert.Equal(Strings.InvalidRouting, settings.RoutingStatus.Text);

        Click(settings.Apply);
        await FaderStudio.UntilAsync(() => settings.RoutingStatus.Text == Strings.Saved, "routage enregistré");
        Assert.True(session.Find<Button>("Connect").IsEnabled);
        Assert.Equal("", session.Find<TextBlock>("Error").Text);
        Assert.Equal(SettingsText.Title, button.Content);
    }

    private static async Task RoutingNeedsTheAdminCodeAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.StartAsync(online: false);
        await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        var settings = session.Window.Settings;
        hide(settings);
        session.Click("SettingsButton"); // Consulter reste libre.
        Assert.True(settings.IsVisible);

        var access = new AccessService(new AccessRepository(studio.Database), TimeProvider.System);
        await access.SetAdminCodeAsync("246810", default);
        access.Session.StartPresenter(1);
        var previous = AccessService.Current;
        AccessService.Current = access;
        try
        {
            Pair(settings, 0).SelectedIndex = 1;
            Pair(settings, 1).SelectedIndex = 0;
            var before = studio.Players.Routing[PlayerId.DeckA];
            bool asked = false;
            _ = settings.Dispatcher.BeginInvoke(() =>
            {
                foreach (var dialog in Application.Current.Windows.OfType<AccessDialog>().ToArray())
                {
                    asked = true;
                    dialog.Close();
                }
            }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Click(settings.Apply);
            Assert.True(asked);
            Assert.Equal(before, studio.Players.Routing[PlayerId.DeckA]);
            Assert.Null(await studio.Settings.GetAsync(RoutingSettings.Key, default));

            access.Session.Elevate();
            Click(settings.Apply);
            await FaderStudio.UntilAsync(() => settings.RoutingStatus.Text == Strings.Saved, "routage enregistré en Admin");
            Assert.NotEqual(before, studio.Players.Routing[PlayerId.DeckA]);
        }
        finally
        {
            AccessService.Current = previous;
        }
    }

    private static async Task SimplifiedModeAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio(xUsb: false);
        await studio.StartAsync(online: false);
        SimplifiedView.Enabled = true;
        try
        {
            await using var session = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
            var settings = session.Window.Settings;
            hide(settings);
            session.Click("SettingsButton");
            // Seule Apparence reste : c'est par elle qu'on quitte le mode simplifié.
            Assert.Equal(["Display"], Sections.Where(name => Find<ListBoxItem>(settings, name + "Item").Visibility == Visibility.Visible));
            Assert.True(settings.AppearanceButton.IsVisible);
            Assert.False(settings.LayoutEditorButton.IsVisible);
            Assert.False(settings.ShortcutsButton.IsVisible);
            Assert.False(settings.AlertSettings.IsVisible);
        }
        finally
        {
            SimplifiedView.Enabled = false;
        }
    }

    private static T Find<T>(Window window, string name) => Assert.IsType<T>(window.FindName(name));

    private static ComboBox Pair(SettingsWindow settings, int index) =>
        ((DockPanel)settings.Routes.Children[index]).Children.OfType<ComboBox>().Single();

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

using AntennaLive.Core;
using System.ComponentModel;
using System.Windows;

namespace AntennaLive.App;

/// <summary>Disposition multi-écrans (PER-01) : menu Disposition, réglages repliés, ouverture des modules au démarrage.</summary>
public partial class MainWindow
{
    private ScreenLayoutService? layout;
    private bool settingsVisible = true;

    private void InitializeLayout(ScreenLayoutService? service)
    {
        layout = service;
        if (service is null)
        {
            LayoutMenuButton.Visibility = Visibility.Collapsed;
            return;
        }
        service.PropertyChanged += (_, _) => ShowLayoutState();
    }

    private async Task LoadLayoutAsync(CancellationToken token)
    {
        if (layout is null)
            return;
        await layout.LoadAsync(token);
        layout.Register(StudioModule.Rundown, this);
        // En plein écran, routage et réglages quittent l'écran d'antenne : le menu Disposition les rouvre.
        settingsVisible = !layout.IsFullscreen;
        ApplySettingsVisibility();
        ShowLayoutState();
    }

    /// <summary>Appelé après l'affichage de la fenêtre principale : ouvre les modules prévus et démarre le cartoucheur.</summary>
    internal async Task StartStudioAsync()
    {
        if (layout is not null)
        {
            if (layout.Layout.Find(StudioModule.CartWall)?.OpenAtStartup == true)
                ShowCartWall();
            if (layout.Layout.Find(StudioModule.Cartridges)?.OpenAtStartup == true)
                ShowCartridges();
            Activate();
        }
        await EnsureCartridgesStarted();
    }

    private void ApplySettingsVisibility()
    {
        // Mode simplifié : la colonne des réglages ne s'affiche jamais (PER-10).
        bool shown = settingsVisible && !SimplifiedView.Enabled;
        var visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = FadeEditor.Visibility = AlertSettings.Visibility = visibility;
        SettingsColumn.Width = shown ? new GridLength(324) : new GridLength(0);
        SettingsToggle.Content = settingsVisible ? LayoutText.HideSettings : LayoutText.ShowSettings;
    }

    private void ShowLayoutState()
    {
        if (layout is null)
            return;
        FullscreenToggle.Content = layout.IsFullscreen ? LayoutText.ExitFullscreen : LayoutText.EnterFullscreen;
        LayoutStatus.Text = layout.Notice;
        LayoutBanner.Visibility = layout.Notice.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void LayoutMenuClick(object sender, RoutedEventArgs e) => LayoutMenu.IsOpen = !LayoutMenu.IsOpen;

    private void FullscreenClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        layout?.ToggleFullscreen();
    }

    private void ReplaceWindowsClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        layout?.ApplyAll();
    }

    private async void RememberLayoutClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (layout is not null)
            await layout.SaveCurrentAsync(lifetime.Token);
    }

    private LayoutEditorWindow? layoutEditor;
    private AppearanceWindow? appearanceWindow;

    private void LayoutEditorClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (layout is null)
            return;
        if (layoutEditor is not null)
        {
            layoutEditor.Activate();
            return;
        }
        layoutEditor = new LayoutEditorWindow(layout) { Owner = this };
        layoutEditor.Closed += (_, _) => layoutEditor = null;
        layoutEditor.Show();
    }

    private async void AppearanceClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (appearanceWindow is not null)
        {
            appearanceWindow.Activate();
            return;
        }
        // Relus à chaque ouverture : l'écran montre ce qui sera appliqué au prochain démarrage.
        var appearance = new AppearancePreferences(rundownSettings);
        var language = new LanguagePreferences(rundownSettings);
        var simplified = new SimplifiedPreferences(rundownSettings);
        bool loadFailed = !await appearance.LoadAsync(lifetime.Token) | !await language.LoadAsync(lifetime.Token)
            | !await simplified.LoadAsync(lifetime.Token);
        appearanceWindow = new AppearanceWindow(appearance, language, simplified, loadFailed) { Owner = this };
        appearanceWindow.Closed += (_, _) => appearanceWindow = null;
        appearanceWindow.Show();
    }

    private void SettingsToggleClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        settingsVisible = !settingsVisible;
        ApplySettingsVisibility();
    }

    private void QuitClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        Close();
    }

    /// <summary>Quitter pendant que la sortie audio est active coupe l'antenne : une confirmation est demandée.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || layout is null)
            return;
        if (Transport.Visibility == Visibility.Visible && !layout.ShuttingDown)
        {
            var answer = MessageBox.Show(this, LayoutText.ConfirmQuit, LayoutText.ConfirmQuitTitle, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        layout.ShuttingDown = true;
    }
}

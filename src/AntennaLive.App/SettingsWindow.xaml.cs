using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AntennaLive.Audio;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Réglages réunis par rubriques (PER-15, ADR-96). Créée avec la fenêtre principale et masquée à la fermeture : les réglages
/// audio sont chargés et appliqués au démarrage, avant toute activation de la sortie, sans que la fenêtre soit affichée.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly StudioPlayers players;
    private readonly StudioOutput output;
    private readonly RoutingSettings routing;
    private readonly FadePreferences fadePreferences;
    private readonly SettingRepository settings;
    private readonly CancellationToken closing;
    private readonly Dictionary<UIElement, ListBoxItem> warnings = [];
    private bool closeForGood;

    internal SettingsWindow(StudioPlayers players, StudioOutput output, RoutingSettings routing, FadePreferences fadePreferences,
        SettingRepository settings, CancellationToken closing)
    {
        this.players = players;
        this.output = output;
        this.routing = routing;
        this.fadePreferences = fadePreferences;
        this.settings = settings;
        this.closing = closing;
        mixDevices = new MixDevicePreferences(settings, output);
        InitializeComponent();
        ShowRundownAlerts();
        Sections.SelectedItem = SimplifiedView.Enabled ? DisplayItem : SoundItem;
    }

    /// <summary>Un réglage enregistré est devenu illisible, ou vient d'être corrigé.</summary>
    internal event Action? WarningsChanged;

    internal bool HasWarning => warnings.Count > 0;

    /// <summary>Charge et applique les réglages. À appeler avant toute activation de la sortie.</summary>
    internal async Task LoadAsync(CancellationToken token)
    {
        await LoadRundownAlertsAsync(token);
        await LoadDevicesAsync(token);
        await LoadSilenceAsync(token);
        await LoadLimiterAsync(token);
        await LoadBeatMixAsync(token);
        await LoadFadesAsync(token);
        await LoadRoutingAsync(token);
    }

    /// <summary>Affiche la fenêtre sur la rubrique d'un réglage illisible s'il y en a un, sinon sur la dernière consultée.</summary>
    internal void Open(Window owner)
    {
        if (!IsVisible)
        {
            Owner = owner;
            ShowApplied();
            if (HasWarning && !SimplifiedView.Enabled)
                Sections.SelectedItem = warnings.Values.First();
            Show();
        }
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Ferme réellement la fenêtre, avec la fenêtre principale.</summary>
    internal void CloseForGood()
    {
        closeForGood = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (closeForGood || e.Cancel)
            return;
        e.Cancel = true;
        Hide();
        Owner?.Activate();
    }

    /// <summary>Une saisie abandonnée ne doit pas passer pour le réglage en vigueur à la réouverture.</summary>
    private void ShowApplied()
    {
        if (output.Limiter is { } limiter)
            ShowLimiter(limiter);
        ShowBeatMix(players.BeatMix);
        ShowFades();
        ShowSilence();
        ShowRundownAlerts();
        ShowRouting();
        Clear(LimiterFields, LimiterStatus);
        Clear(BeatMixFields, BeatMixStatus);
        Clear(FadeEditor, FadeStatus);
        Clear(SilenceFields, SilenceStatus);
        Clear(RundownAlertEditor, RundownAlertStatus);
        if (!warnings.ContainsKey(DeviceEditor))
            RelistDevices(output.Devices);

        void Clear(UIElement editor, TextBlock status)
        {
            if (!warnings.ContainsKey(editor))
                status.Text = "";
        }
    }

    private void SectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var (item, page) in new (ListBoxItem, StackPanel)[]
                 {
                     (SoundItem, SoundPage), (RoutingItem, RoutingPage), (SafetyItem, SafetyPage), (LinksItem, LinksPage),
                     (DisplayItem, DisplayPage), (AccessItem, AccessPage), (MaintenanceItem, MaintenancePage)
                 })
            page.Visibility = ReferenceEquals(Sections.SelectedItem, item) ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.ScrollToTop();
    }

    private void Warn(UIElement editor, ListBoxItem section)
    {
        warnings[editor] = section;
        WarningsChanged?.Invoke();
    }

    private void ClearWarning(UIElement editor)
    {
        if (warnings.Remove(editor))
            WarningsChanged?.Invoke();
    }

    /// <summary>Pinceau du thème unique (PER-04).</summary>
    private Brush Themed(string key) => (Brush)FindResource(key);
}

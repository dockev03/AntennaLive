using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;

namespace AntennaLive.App;

/// <summary>
/// Affecte chaque module à un écran, en plein écran ou en fenêtre, mémorise et rouvre les positions (PER-01). Tout se
/// passe sur le thread de l'interface : rien ne touche au moteur audio, une panne d'écran ne coupe jamais l'antenne.
/// </summary>
public sealed class ScreenLayoutService : ObservableObject
{
    private static readonly TimeSpan DisplayChangeDelay = TimeSpan.FromSeconds(1);

    private readonly IMonitorProvider monitors;
    private readonly LayoutPreferences preferences;
    private readonly Dictionary<StudioModule, Window> windows = [];
    private readonly Dictionary<StudioModule, bool> fullscreenNow = [];
    private readonly HashSet<StudioModule> degraded = [];
    private readonly DispatcherTimer debounce = new() { Interval = DisplayChangeDelay };
    private StudioLayout? layout;

    public ScreenLayoutService(IMonitorProvider monitors, LayoutPreferences preferences)
    {
        this.monitors = monitors;
        this.preferences = preferences;
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            HandleDisplayChange();
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>Vrai une fois l'application en cours de fermeture : les fenêtres peuvent alors se fermer pour de bon.</summary>
    public bool ShuttingDown { get; set; }

    /// <summary>Message d'état de la disposition (écran absent ou retrouvé, mémorisation). Vide : rien à signaler.</summary>
    public string Notice { get; private set => SetProperty(ref field, value); } = "";

    public bool IsFullscreen { get; private set => SetProperty(ref field, value); }

    /// <summary>Disposition en vigueur : l'enregistrée complétée par les défauts, ou les défauts calculés sur les écrans présents.</summary>
    public StudioLayout Layout => layout ??= Resolve();

    private StudioLayout Resolve()
    {
        var defaults = StudioLayout.CreateDefault(monitors.GetMonitors());
        return preferences.Saved?.WithDefaults(defaults) ?? defaults;
    }

    /// <summary>Faux si la disposition enregistrée était illisible : les défauts sont alors utilisés et un message est posé.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        bool valid = await preferences.LoadAsync(token);
        layout = null;
        IsFullscreen = Layout.Modules.Any(m => m.Module != StudioModule.Library && m.Fullscreen);
        if (!valid)
            Notice = LayoutText.LoadError;
        return valid;
    }

    /// <summary>Écrans présents, pour l'écran de disposition (PER-05).</summary>
    public IReadOnlyList<MonitorInfo> Monitors => monitors.GetMonitors();

    /// <summary>
    /// Met en vigueur une disposition modifiée à l'écran (PER-05) : les fenêtres ouvertes sont replacées, puis la
    /// disposition est enregistrée si <paramref name="remember"/>. L'ouverture au démarrage ne vaut qu'au démarrage suivant.
    /// </summary>
    public async Task<bool> ApplyEditedAsync(StudioLayout edited, bool remember, CancellationToken token)
    {
        if (!edited.IsValid)
            return false;
        layout = edited;
        ApplyAll();
        if (!remember)
            return true;
        try
        {
            await preferences.SaveAsync(edited, token);
        }
        catch (Exception)
        {
            Notice = LayoutText.SaveError;
            return false;
        }
        Notice = LayoutText.Saved;
        return true;
    }

    public LayoutPlan Plan() => LayoutPlanner.Plan(Layout, monitors.GetMonitors());

    /// <summary>
    /// Associe une fenêtre à un module avant son affichage : sa position est posée à l'initialisation de la fenêtre
    /// native, F11 bascule le plein écran, et la fermeture accidentelle d'une fenêtre d'antenne est refusée.
    /// </summary>
    public void Register(StudioModule module, Window window)
    {
        windows[module] = window;
        if (!window.IsLoaded)
            window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SourceInitialized += (_, _) => Apply(module);
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F11)
            {
                e.Handled = true;
                ToggleFullscreen();
            }
        };
        window.Closing += (_, e) => GuardClosing(module, window, e);
        window.Closed += (_, _) =>
        {
            if (windows.GetValueOrDefault(module) == window)
            {
                windows.Remove(module);
                fullscreenNow.Remove(module);
                degraded.Remove(module);
            }
        };
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
            Apply(module);
    }

    private void GuardClosing(StudioModule module, Window window, System.ComponentModel.CancelEventArgs e)
    {
        if (ShuttingDown || module == StudioModule.Rundown)
            return;
        if (module == StudioModule.Cartridges)
        {
            // Le cartoucheur vit avec l'application : fermer la fenêtre la masque seulement.
            e.Cancel = true;
            window.Hide();
        }
        else if (fullscreenNow.GetValueOrDefault(module))
        {
            e.Cancel = true;
        }
    }

    public void Apply(StudioModule module)
    {
        if (!windows.TryGetValue(module, out var window))
            return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || Plan().Find(module) is not { } placement)
            return;
        fullscreenNow[module] = placement.Fullscreen;
        if (placement.Degraded)
            degraded.Add(module);
        else
            degraded.Remove(module);
        window.WindowStyle = placement.Fullscreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        window.ResizeMode = placement.Fullscreen ? ResizeMode.NoResize : ResizeMode.CanResize;
        if (window.WindowState != WindowState.Normal)
            window.WindowState = WindowState.Normal;
        Win32MonitorProvider.Place(handle, placement.Bounds);
    }

    /// <summary>Replace toutes les fenêtres selon la disposition : à la demande, jamais seul au retour d'un écran.</summary>
    public void ApplyAll()
    {
        foreach (var module in windows.Keys.ToArray())
            Apply(module);
        UpdateNotice();
    }

    public void ToggleFullscreen()
    {
        layout = Layout.WithFullscreen(!IsFullscreen);
        IsFullscreen = !IsFullscreen;
        ApplyAll();
    }

    /// <summary>Enregistre la position actuelle de chaque fenêtre ouverte. Une fenêtre de secours n'est pas mémorisée.</summary>
    public async Task<bool> SaveCurrentAsync(CancellationToken token)
    {
        var open = new List<(StudioModule, PixelRect, bool)>();
        foreach (var (module, window) in windows)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero && window.IsVisible && Win32MonitorProvider.GetWindowBounds(handle) is { } bounds)
                open.Add((module, bounds, degraded.Contains(module)));
        }
        var (merged, skipped) = LayoutPlanner.Merge(Layout, open, monitors.GetMonitors());
        layout = merged;
        try
        {
            await preferences.SaveAsync(merged, token);
        }
        catch (Exception)
        {
            Notice = LayoutText.SaveError;
            return false;
        }
        Notice = skipped.Count == 0 ? LayoutText.Saved : string.Format(LayoutText.SavedPartial, skipped.Count);
        return true;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        dispatcher?.BeginInvoke(() =>
        {
            debounce.Stop();
            debounce.Start();
        });
    }

    /// <summary>
    /// Écran branché, débranché ou changé de résolution ou de DPI. Une fenêtre dont l'écran a disparu passe en secours
    /// sur l'écran principal. Une fenêtre en secours dont l'écran revient ne bouge pas toute seule en pleine émission.
    /// </summary>
    internal void HandleDisplayChange()
    {
        if (preferences.Saved is null)
        {
            // Rien de mémorisé : les défauts suivent les écrans présents.
            layout = StudioLayout.CreateDefault(monitors.GetMonitors());
            IsFullscreen = layout.Modules.Any(m => m.Module != StudioModule.Library && m.Fullscreen);
        }
        var plan = Plan();
        foreach (var module in windows.Keys.ToArray())
        {
            // Déjà en secours : on ne bouge pas, que son écran soit revenu ou non.
            if (!degraded.Contains(module))
                Apply(module);
        }
        UpdateNotice();
    }

    private void UpdateNotice()
    {
        var plan = Plan();
        var lost = degraded.Where(m => Layout.Find(m)?.MonitorId is not null).ToArray();
        int fallback = lost.Length;
        bool returned = lost.Any(m => plan.Find(m) is { Degraded: false });
        Notice = returned ? LayoutText.ScreenBack
            : fallback > 0 ? string.Format(LayoutText.ScreenMissing, fallback)
            : "";
    }
}

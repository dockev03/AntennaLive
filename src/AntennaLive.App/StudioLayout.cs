namespace AntennaLive.App;

public enum StudioModule
{
    Rundown,
    CartWall,
    Cartridges,
    Library
}

/// <summary>Disposition d'un module : écran, zone, plein écran ou fenêtre, ouverture au démarrage.</summary>
public sealed record ModuleLayout(StudioModule Module, string? MonitorId, RelativeRect Area, bool Fullscreen, bool OpenAtStartup);

public sealed record StudioLayout(IReadOnlyList<ModuleLayout> Modules)
{
    public ModuleLayout? Find(StudioModule module) => Modules.FirstOrDefault(m => m.Module == module);

    public bool IsValid =>
        Modules.Select(m => m.Module).Distinct().Count() == Modules.Count &&
        Modules.All(m => Enum.IsDefined(m.Module) && m.Area.IsValid && m.MonitorId is not { Length: 0 });

    /// <summary>Complète par les modules absents de cette disposition (fichier ancien ou partiel).</summary>
    public StudioLayout WithDefaults(StudioLayout defaults) => new(
        [.. Modules, .. defaults.Modules.Where(d => Find(d.Module) is null)]);

    public StudioLayout Replace(ModuleLayout layout) => new(
        [.. Modules.Select(m => m.Module == layout.Module ? layout : m)]);

    /// <summary>Bascule le plein écran des trois modules d'antenne. La médiathèque reste une fenêtre.</summary>
    public StudioLayout WithFullscreen(bool fullscreen) => new(
        [.. Modules.Select(m => m.Module == StudioModule.Library ? m : m with { Fullscreen = fullscreen })]);

    /// <summary>
    /// Disposition par défaut, déduite des écrans présents : le plus grand (le 34") porte le conducteur à gauche et le cart
    /// wall à droite, 50/50 ; l'autre (le 24") le cartoucheur. Avec moins de deux écrans, rien n'est affecté : les fenêtres
    /// s'ouvrent en secours sur l'écran principal. Cette disposition n'est jamais enregistrée toute seule.
    /// </summary>
    public static StudioLayout CreateDefault(IReadOnlyList<MonitorInfo> monitors)
    {
        var ordered = monitors
            .OrderByDescending(m => (long)m.Bounds.Width * m.Bounds.Height)
            .ThenByDescending(m => m.IsPrimary)
            .ToArray();
        var wide = ordered.Length >= 2 ? ordered[0] : null;
        var other = ordered.Length >= 2 ? ordered[1] : null;
        bool both = wide is not null && other is not null;
        return new StudioLayout(
        [
            new ModuleLayout(StudioModule.Rundown, wide?.Id, new RelativeRect(0, 0, 0.5, 1), both, true),
            new ModuleLayout(StudioModule.CartWall, wide?.Id, new RelativeRect(0.5, 0, 0.5, 1), both, true),
            new ModuleLayout(StudioModule.Cartridges, other?.Id, RelativeRect.Full, both, true),
            new ModuleLayout(StudioModule.Library, other?.Id, new RelativeRect(0.04, 0.04, 0.92, 0.92), false, false)
        ]);
    }
}

/// <summary>Résultat du calcul pour un module. <c>Degraded</c> : écran absent, fenêtre de secours sur l'écran principal.</summary>
public sealed record Placement(StudioModule Module, PixelRect Bounds, bool Fullscreen, string? MonitorId, bool Degraded);

public sealed record LayoutPlan(IReadOnlyList<Placement> Placements, IReadOnlyList<string> MissingMonitorIds)
{
    public Placement? Find(StudioModule module) => Placements.FirstOrDefault(p => p.Module == module);
}

/// <summary>Calcul pur des emplacements : aucun accès à WPF ni à Windows, donc testable sans écran.</summary>
public static class LayoutPlanner
{
    private const double FallbackShare = 0.8;
    private const int CascadeStep = 40;

    public static LayoutPlan Plan(StudioLayout layout, IReadOnlyList<MonitorInfo> monitors)
    {
        var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
        var placements = new List<Placement>();
        var missing = new List<string>();
        int cascade = 0;
        foreach (var module in layout.Modules)
        {
            var monitor = module.MonitorId is { } id ? monitors.FirstOrDefault(m => m.Id == id) : null;
            if (monitor is not null)
            {
                placements.Add(new Placement(module.Module, module.Area.ToPixels(monitor.WorkArea), module.Fullscreen,
                    monitor.Id, false));
                continue;
            }
            if (module.MonitorId is { } absent && !missing.Contains(absent))
                missing.Add(absent);
            placements.Add(new Placement(module.Module, Fallback(primary, cascade++), false, null, true));
        }
        return new LayoutPlan(placements, missing);
    }

    /// <summary>Fenêtre de secours : 80 % de la zone de travail principale, décalée en cascade, jamais hors de la zone.</summary>
    private static PixelRect Fallback(MonitorInfo? primary, int index)
    {
        var area = primary?.WorkArea ?? new PixelRect(0, 0, 1280, 720);
        int width = (int)(area.Width * FallbackShare);
        int height = (int)(area.Height * FallbackShare);
        int x = Math.Min(area.X + (area.Width - width) / 2 + index * CascadeStep, area.Right - width);
        int y = Math.Min(area.Y + (area.Height - height) / 2 + index * CascadeStep, area.Bottom - height);
        return new PixelRect(x, y, width, height);
    }

    /// <summary>
    /// Écran qui porte le plus d'une fenêtre, et ses fractions. Une fenêtre entièrement hors de tout écran n'a pas
    /// d'écran : <c>null</c>.
    /// </summary>
    public static (string MonitorId, RelativeRect Area)? Capture(PixelRect window, IReadOnlyList<MonitorInfo> monitors)
    {
        var best = monitors
            .Select(m => (Monitor: m, Overlap: window.IntersectionArea(m.WorkArea)))
            .Where(x => x.Overlap > 0)
            .OrderByDescending(x => x.Overlap)
            .FirstOrDefault();
        return best.Monitor is null ? null : (best.Monitor.Id, RelativeRect.From(window, best.Monitor.WorkArea));
    }

    /// <summary>
    /// Disposition à enregistrer d'après les fenêtres actuelles. Une fenêtre de secours n'est pas mémorisée : elle
    /// remplacerait l'écran réel par l'écran principal. Retourne aussi les modules laissés tels quels.
    /// </summary>
    public static (StudioLayout Layout, IReadOnlyList<StudioModule> Skipped) Merge(StudioLayout current,
        IEnumerable<(StudioModule Module, PixelRect Window, bool Degraded)> windows, IReadOnlyList<MonitorInfo> monitors)
    {
        var layout = current;
        var skipped = new List<StudioModule>();
        foreach (var (module, window, degraded) in windows)
        {
            if (current.Find(module) is not { } existing)
                continue;
            if (degraded || Capture(window, monitors) is not { } captured)
            {
                skipped.Add(module);
                continue;
            }
            layout = layout.Replace(existing with { MonitorId = captured.MonitorId, Area = captured.Area });
        }
        return (layout, skipped);
    }
}

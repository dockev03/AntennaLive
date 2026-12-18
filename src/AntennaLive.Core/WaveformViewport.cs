namespace AntennaLive.Core;

/// <summary>
/// Fenêtre visible d'une forme d'onde (MED-08) : conversions temps ↔ pixel, zoom centré sur un point, défilement et
/// aimantation. Pure arithmétique, sans WPF : l'éditeur la teste sans fenêtre.
/// </summary>
public sealed class WaveformViewport(TimeSpan duration, double width)
{
    /// <summary>Zoom maximal : une milliseconde par pixel, la finesse des crêtes calculées.</summary>
    public static readonly TimeSpan MinPerPixel = TimeSpan.FromMilliseconds(1);

    public TimeSpan Duration { get; } = duration;
    public double Width { get; private set; } = Math.Max(1, width);
    public TimeSpan Start { get; private set; }
    public TimeSpan PerPixel { get; private set; } = FitPerPixel(duration, Math.Max(1, width));
    public TimeSpan Visible => TimeSpan.FromTicks((long)(PerPixel.Ticks * Width));
    public bool IsFitted => Visible >= Duration;

    public TimeSpan TimeAt(double x) => Clamp(Start + TimeSpan.FromTicks((long)Math.Round(PerPixel.Ticks * x)));

    public double XAt(TimeSpan time) => (time - Start).Ticks / (double)PerPixel.Ticks;

    public void Resize(double width)
    {
        // Le centre visible reste en place, sauf quand tout le fichier tenait déjà.
        bool fitted = IsFitted;
        var centre = Start + Visible / 2;
        Width = Math.Max(1, width);
        if (fitted)
        {
            Fit();
            return;
        }
        Start = centre - Visible / 2;
        Constrain();
    }

    public void Fit()
    {
        PerPixel = FitPerPixel(Duration, Width);
        Start = TimeSpan.Zero;
    }

    /// <summary>Multiplie le zoom par <paramref name="factor"/> en gardant le temps sous <paramref name="x"/> en place.</summary>
    public void ZoomAt(double x, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
            return;
        var anchor = TimeAt(x);
        long ticks = (long)Math.Round(PerPixel.Ticks / factor);
        PerPixel = TimeSpan.FromTicks(Math.Clamp(ticks, MinPerPixel.Ticks, FitPerPixel(Duration, Width).Ticks));
        Start = anchor - TimeSpan.FromTicks((long)Math.Round(PerPixel.Ticks * x));
        Constrain();
    }

    public void Pan(double pixels)
    {
        Start += TimeSpan.FromTicks((long)Math.Round(PerPixel.Ticks * pixels));
        Constrain();
    }

    /// <summary>Fait défiler la fenêtre pour que <paramref name="time"/> reste visible, avec une marge de 10 %.</summary>
    public void Reveal(TimeSpan time)
    {
        double x = XAt(time);
        double margin = Width * 0.1;
        if (x < margin)
            Pan(x - margin);
        else if (x > Width - margin)
            Pan(x - (Width - margin));
    }

    /// <summary>
    /// Le candidat le plus proche de <paramref name="time"/> s'il est à moins de <paramref name="tolerance"/> pixels,
    /// sinon le temps inchangé : un marqueur se cale sur un autre marqueur ou sur un cue proposé.
    /// </summary>
    public TimeSpan Snap(TimeSpan time, IEnumerable<TimeSpan> candidates, double tolerance)
    {
        var best = time;
        double distance = tolerance;
        foreach (var candidate in candidates)
        {
            double gap = Math.Abs(XAt(candidate) - XAt(time));
            if (gap <= distance)
            {
                best = candidate;
                distance = gap;
            }
        }
        return best;
    }

    private void Constrain()
    {
        var latest = Duration - Visible;
        Start = latest <= TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromTicks(Math.Clamp(Start.Ticks, 0, latest.Ticks));
    }

    private TimeSpan Clamp(TimeSpan time) =>
        TimeSpan.FromTicks(Math.Clamp(time.Ticks, 0, Math.Max(0, Duration.Ticks)));

    private static TimeSpan FitPerPixel(TimeSpan duration, double width) =>
        TimeSpan.FromTicks(Math.Max(MinPerPixel.Ticks, (long)Math.Ceiling(duration.Ticks / width)));
}

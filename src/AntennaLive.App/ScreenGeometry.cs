namespace AntennaLive.App;

/// <summary>Rectangle en pixels physiques de l'écran virtuel Windows.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public long IntersectionArea(PixelRect other)
    {
        long width = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        long height = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return width <= 0 || height <= 0 ? 0 : width * height;
    }
}

/// <summary>
/// Rectangle exprimé en fractions (0 à 1) de la zone de travail d'un écran : il survit à un changement de résolution
/// ou de DPI, ce qu'un rectangle en pixels ne ferait pas (PER-01).
/// </summary>
public readonly record struct RelativeRect(double X, double Y, double Width, double Height)
{
    public const double MinimumSize = 0.1;
    private const double Tolerance = 1e-6;

    public static RelativeRect Full => new(0, 0, 1, 1);

    public bool IsValid =>
        double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height) &&
        X >= 0 && Y >= 0 && Width >= MinimumSize && Height >= MinimumSize &&
        X + Width <= 1 + Tolerance && Y + Height <= 1 + Tolerance;

    /// <summary>Les bords sont arrondis, pas les tailles : deux moitiés d'un écran se touchent sans trou ni recouvrement.</summary>
    public PixelRect ToPixels(PixelRect area)
    {
        int left = (int)Math.Round(area.X + X * area.Width);
        int top = (int)Math.Round(area.Y + Y * area.Height);
        int right = (int)Math.Round(area.X + Math.Min(1, X + Width) * area.Width);
        int bottom = (int)Math.Round(area.Y + Math.Min(1, Y + Height) * area.Height);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>Fractions d'une fenêtre dans une zone de travail, bornées à la zone et arrondies à 4 décimales.</summary>
    public static RelativeRect From(PixelRect window, PixelRect area)
    {
        if (area.IsEmpty)
            return Full;
        double width = Math.Clamp((double)window.Width / area.Width, MinimumSize, 1);
        double height = Math.Clamp((double)window.Height / area.Height, MinimumSize, 1);
        double x = Math.Clamp((double)(window.X - area.X) / area.Width, 0, 1 - width);
        double y = Math.Clamp((double)(window.Y - area.Y) / area.Height, 0, 1 - height);
        return new RelativeRect(Math.Round(x, 4), Math.Round(y, 4), Math.Round(width, 4), Math.Round(height, 4));
    }
}

/// <summary>Un écran : identifiant stable (chemin d'interface du moniteur), surface totale et zone de travail.</summary>
public sealed record MonitorInfo(string Id, PixelRect Bounds, PixelRect WorkArea, bool IsPrimary);

public interface IMonitorProvider
{
    IReadOnlyList<MonitorInfo> GetMonitors();
}

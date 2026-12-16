using System.Windows;

namespace AntennaLive.App;

public enum TouchGestureKind
{
    Undecided,
    Pan,
    Drag
}

/// <summary>
/// Distingue, pour un doigt posé sur une ligne de liste, le défilement du glisser-déposer (PER-02). Un glissement
/// vertical immédiat fait défiler. Le glisser commence après un appui maintenu, ou par un geste surtout horizontal.
/// Le choix est définitif jusqu'au relâchement. Logique pure : le temps est fourni par l'appelant.
/// </summary>
public sealed class TouchGestureTracker(TimeSpan hold, double slop)
{
    public static readonly TimeSpan DefaultHold = TimeSpan.FromMilliseconds(400);

    private Point origin;
    private TimeSpan started;

    public TouchGestureKind Kind { get; private set; }
    public bool Active { get; private set; }

    public TouchGestureTracker() : this(DefaultHold, SystemParameters.MinimumVerticalDragDistance)
    {
    }

    public void Down(Point position, TimeSpan now)
    {
        origin = position;
        started = now;
        Kind = TouchGestureKind.Undecided;
        Active = true;
    }

    public TouchGestureKind Move(Point position, TimeSpan now)
    {
        if (!Active || Kind != TouchGestureKind.Undecided)
            return Kind;
        double dx = Math.Abs(position.X - origin.X);
        double dy = Math.Abs(position.Y - origin.Y);
        if (Math.Max(dx, dy) < slop)
            return Kind;
        if (now - started >= hold || dx > 2 * dy)
            Kind = TouchGestureKind.Drag;
        else
            Kind = TouchGestureKind.Pan;
        return Kind;
    }

    /// <summary>Fin du geste. Vrai si c'était un simple appui (ni défilement ni glisser).</summary>
    public bool Up()
    {
        bool tap = Active && Kind == TouchGestureKind.Undecided;
        Active = false;
        Kind = TouchGestureKind.Undecided;
        return tap;
    }

    public void Cancel()
    {
        Active = false;
        Kind = TouchGestureKind.Undecided;
    }
}

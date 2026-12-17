namespace AntennaLive.App;

/// <summary>
/// Appui long du bouton panique (ANI-03). Un appui qui atteint <see cref="Duration"/> déclenche une seule fois ;
/// il faut relâcher pour réarmer. Un relâchement avant la fin annule.
/// </summary>
public sealed class PanicHold(TimeProvider clock, TimeSpan? duration = null)
{
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromMilliseconds(1500);

    private long? pressedAt;
    private bool fired;

    public TimeSpan Duration { get; } = duration ?? DefaultDuration;

    public bool IsHolding => pressedAt is not null;

    /// <summary>De 0 à 1. Reste à 1 après le déclenchement tant que le bouton est tenu.</summary>
    public double Progress => pressedAt is { } start
        ? Math.Min(1, clock.GetElapsedTime(start).TotalMilliseconds / Duration.TotalMilliseconds)
        : 0;

    public void Press()
    {
        if (pressedAt is not null)
            return;
        pressedAt = clock.GetTimestamp();
        fired = false;
    }

    public void Release()
    {
        pressedAt = null;
        fired = false;
    }

    /// <summary>Vrai une seule fois par appui, au moment où la durée est atteinte.</summary>
    public bool Poll()
    {
        if (pressedAt is null || fired || Progress < 1)
            return false;
        return fired = true;
    }
}

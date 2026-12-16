namespace AntennaLive.Integrations.X32;

public enum X32FaderMove { None, Raised, Lowered }

/// <summary>
/// Position levée ou baissée d'un fader (X32-02), sans réseau ni horloge : l'appelant fournit le temps écoulé.
/// La première valeur sert de référence et n'est jamais un geste. La montée est immédiate, la descente est confirmée
/// par <see cref="Confirm"/> après <see cref="LowerDelay"/>.
/// </summary>
public sealed class X32FaderState
{
    /// <summary>Délai anti-rebond de la descente.</summary>
    public static readonly TimeSpan LowerDelay = TimeSpan.FromMilliseconds(30);

    private float level;
    private TimeSpan? loweredSince;

    /// <summary>Null tant que la console n'a pas donné la position.</summary>
    public bool? IsRaised { get; private set; }

    /// <summary>Vrai quand une descente attend sa confirmation.</summary>
    public bool IsLowering => loweredSince is not null;

    public X32FaderMove Update(float value, int thresholdPercent, TimeSpan now)
    {
        level = value;
        bool above = value > thresholdPercent / 100f;
        if (IsRaised is null)
        {
            IsRaised = above;
            return X32FaderMove.None;
        }
        if (IsRaised == false)
        {
            if (!above)
                return X32FaderMove.None;
            IsRaised = true;
            return X32FaderMove.Raised;
        }
        if (value <= LowerLimit(thresholdPercent))
            loweredSince ??= now;
        else
            loweredSince = null;
        return X32FaderMove.None;
    }

    public X32FaderMove Confirm(TimeSpan now)
    {
        if (loweredSince is not { } since || now - since < LowerDelay)
            return X32FaderMove.None;
        loweredSince = null;
        IsRaised = false;
        return X32FaderMove.Lowered;
    }

    /// <summary>Applique un nouveau seuil à la position connue. Un changement de réglage n'est jamais un geste.</summary>
    public void Rebase(int thresholdPercent)
    {
        loweredSince = null;
        if (IsRaised is not null)
            IsRaised = level > thresholdPercent / 100f;
    }

    /// <summary>Hystérésis : deux points sous le seuil, ou la moitié d'un seuil très bas.</summary>
    internal static float LowerLimit(int thresholdPercent) => Math.Max(thresholdPercent - 2, thresholdPercent / 2f) / 100f;
}

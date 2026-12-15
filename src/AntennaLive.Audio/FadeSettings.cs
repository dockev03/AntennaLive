namespace AntennaLive.Audio;

public enum FadeCurve { Linear, EqualPower }

public sealed record FadeSettings
{
    public static FadeSettings None { get; } = new(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, FadeCurve.Linear);

    public TimeSpan FadeIn { get; }
    public TimeSpan FadeOut { get; }
    public TimeSpan Crossfade { get; }
    public FadeCurve Curve { get; }

    public FadeSettings(TimeSpan fadeIn, TimeSpan fadeOut, TimeSpan crossfade, FadeCurve curve)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fadeIn, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(fadeOut, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(crossfade, TimeSpan.Zero);
        if (!Enum.IsDefined(curve))
            throw new ArgumentOutOfRangeException(nameof(curve));
        FadeIn = fadeIn;
        FadeOut = fadeOut;
        Crossfade = crossfade;
        Curve = curve;
    }

    internal static long Frames(TimeSpan duration) => (long)Math.Round(duration.TotalSeconds * Player.SampleRate);

    // Both endpoints belong to the ramp. A single frame takes the final gain.
    internal float Gain(long offset, long length, bool rising)
    {
        if (length <= 1 || offset >= length - 1)
            return rising ? 1 : 0;
        float progress = (float)offset / (length - 1);
        float fraction = rising ? progress : 1 - progress;
        return Curve == FadeCurve.Linear ? fraction : MathF.Sin(fraction * (MathF.PI / 2));
    }
}

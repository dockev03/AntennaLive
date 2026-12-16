namespace AntennaLive.Core;

// All positions are relative to the beginning of the file. Cue out is exclusive.
public readonly record struct PlaybackMarkers(TimeSpan? CueIn = null, TimeSpan? IntroEnd = null,
    TimeSpan? Segue = null, TimeSpan? OutroStart = null, TimeSpan? FadeOut = null, TimeSpan? CueOut = null)
{
    public bool Fits(TimeSpan duration)
    {
        var start = CueIn ?? TimeSpan.Zero;
        var end = CueOut ?? duration;
        return start >= TimeSpan.Zero && start < end && end <= duration &&
            Contains(IntroEnd) && Contains(Segue) && Contains(OutroStart) && Contains(FadeOut);

        bool Contains(TimeSpan? point) => point is not { } value || (value >= start && value < end);
    }
}

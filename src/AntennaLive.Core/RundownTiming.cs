namespace AntennaLive.Core;

public enum RundownMode { Manual, Assisted, Auto }
public enum RundownTransition { Auto, Stop, Fade, Cut }

public interface IClock
{
    DateTimeOffset Now { get; }
    DateTimeOffset UtcNow => Now.ToUniversalTime();
}

public static class RundownTiming
{
    public static bool CanAdvance(RundownMode mode, RundownTransition transition) =>
        mode == RundownMode.Auto || (mode == RundownMode.Assisted && transition != RundownTransition.Stop);

    public static bool CanStartFromIdle(RundownMode mode) => mode == RundownMode.Auto;

    public static TimeSpan NextOffset(RundownTransition transition, TimeSpan duration, TimeSpan? segue,
        TimeSpan crossfade, TimeSpan nextDuration) => transition switch
        {
            RundownTransition.Auto or RundownTransition.Cut when segue >= TimeSpan.Zero && segue < duration =>
                segue.Value,
            RundownTransition.Fade => duration - Overlap(duration, nextDuration, crossfade),
            _ => duration
        };

    public static TimeSpan Overlap(TimeSpan remaining, TimeSpan nextDuration, TimeSpan crossfade) =>
        Min(Min(remaining, crossfade), nextDuration);

    public static DateTimeOffset EstimateNext(DateTimeOffset start, TimeSpan offset, TimeSpan elapsed) =>
        start + (offset > elapsed ? offset - elapsed : TimeSpan.Zero);

    public static (TimeSpan Start, TimeSpan End) PlaybackRange(TimeSpan duration, PlaybackMarkers markers)
    {
        var end = markers.CueOut is { } cueOut && cueOut > TimeSpan.Zero && cueOut < duration ? cueOut : duration;
        var cueIn = markers.CueIn.GetValueOrDefault();
        return (cueIn > TimeSpan.Zero && cueIn < end ? cueIn : TimeSpan.Zero, end);
    }

    public static TimeSpan? SegueOffset(PlaybackMarkers markers, TimeSpan start, TimeSpan end) =>
        markers.Segue is { } segue && segue >= start && segue < end ? segue - start : null;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}

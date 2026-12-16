namespace AntennaLive.Core;

public sealed record MediaItem(long Id, string Path, string Title, string? Artist, string? Album,
    long? Year, string? Genre, long DurationTicks, long? CategoryId)
{
    public TimeSpan Duration => TimeSpan.FromTicks(DurationTicks);
    public PlaybackMarkers Markers { get; init; }
}

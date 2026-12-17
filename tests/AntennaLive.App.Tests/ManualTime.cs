namespace AntennaLive.App.Tests;

/// <summary>Horloge avancée à la main, en UTC : les règles de timing se testent sans attente réelle.</summary>
internal sealed class ManualTime(DateTimeOffset start) : TimeProvider
{
    private long ticks;

    public ManualTime() : this(new DateTimeOffset(2026, 12, 17, 9, 59, 58, TimeSpan.Zero)) { }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => ticks;
    public override DateTimeOffset GetUtcNow() => start + TimeSpan.FromTicks(ticks);
    public void Advance(double seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
}

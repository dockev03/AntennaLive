using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Heure du poste décalée comme celle du conducteur pendant une répétition (CON-26) : la grande horloge la suit.</summary>
internal sealed class ShiftedTimeProvider(TimeProvider inner, RehearsalClock clock) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow() + clock.Offset;
    public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;
    public override long GetTimestamp() => inner.GetTimestamp();
    public override long TimestampFrequency => inner.TimestampFrequency;
}

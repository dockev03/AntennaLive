using AntennaLive.Core;

namespace AntennaLive.Audio;

/// <summary>Les échéances sont calculées hors rendu. Le rendu ne lit que l'instantané et l'horloge monotone.</summary>
internal sealed class PlaybackValidity(TimeProvider time, IClock? clock)
{
    private readonly Lock control = new();
    private Dictionary<long, MediaValidity> periods = [];
    private Dictionary<long, (long From, long Until)> bounds = [];
    private (DateTimeOffset Utc, long Timestamp, TimeZoneInfo Zone)? reference;

    public void Replace(IEnumerable<KeyValuePair<long, MediaValidity>> values)
    {
        lock (control)
        {
            periods = values.Where(pair => pair.Value != default).ToDictionary();
            UpdateDeadlines();
        }
    }

    public void Set(long id, MediaValidity validity)
    {
        lock (control)
        {
            if (validity == default)
                periods.Remove(id);
            else
                periods[id] = validity;
            UpdateDeadlines();
        }
    }

    // L'interface recale les échéances si l'heure ou le fuseau du poste a changé.
    public void Synchronize()
    {
        lock (control)
        {
            if (periods.Count > 0 && reference is { } sample &&
                (!ReferenceEquals(sample.Zone, time.LocalTimeZone) ||
                 ((UtcNow - sample.Utc) - time.GetElapsedTime(sample.Timestamp)).Duration() > TimeSpan.FromSeconds(1)))
                UpdateDeadlines();
        }
    }

    private DateTimeOffset UtcNow => clock?.UtcNow ?? time.GetUtcNow();

    private void UpdateDeadlines()
    {
        var now = UtcNow;
        long timestamp = time.GetTimestamp();
        var zone = time.LocalTimeZone;
        reference = (now, timestamp, zone);
        var deadlines = new Dictionary<long, (long, long)>(periods.Count);
        foreach (var (id, period) in periods)
            deadlines[id] = (Deadline(period.From == DateOnly.MinValue ? null : period.From, long.MinValue),
                Deadline(period.To == DateOnly.MaxValue ? null : period.To?.AddDays(1), long.MaxValue));
        Volatile.Write(ref bounds, deadlines);

        long Deadline(DateOnly? date, long unbounded)
        {
            if (date is not { } day)
                return unbounded;
            var local = day.ToDateTime(TimeOnly.MinValue);
            while (zone.IsInvalidTime(local))
                local = local.AddMinutes(1);
            // Si minuit existe deux fois, le jour commence à la première occurrence.
            var offset = zone.IsAmbiguousTime(local)
                ? zone.GetAmbiguousTimeOffsets(local).Max()
                : zone.GetUtcOffset(local);
            double distance = (new DateTimeOffset(local, offset) - now).TotalSeconds * time.TimestampFrequency;
            return (long)Math.Clamp(distance, long.MinValue / 2d, long.MaxValue / 2d) + timestamp;
        }
    }

    public bool Allows(long? mediaId, TimeSpan delay = default)
    {
        if (mediaId is not { } id || !Volatile.Read(ref bounds).TryGetValue(id, out var period))
            return true;
        long at = time.GetTimestamp() + (long)(delay.TotalSeconds * time.TimestampFrequency);
        return at >= period.From && at < period.Until;
    }
}

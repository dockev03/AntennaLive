using Dapper;

namespace AntennaLive.Data;

public sealed record AsRunEntry(string EventId, long StartedUtcTicks, string Source, long? MediaId,
    long? RundownId, string? RundownItemId, string Title, string? Artist)
{
    // SQLite reports NULL columns without their declared CLR type.
    private AsRunEntry() : this("", 0, "", null, null, null, "", null) { }

    public DateTimeOffset StartedUtc => new(StartedUtcTicks, TimeSpan.Zero);
    public DateTimeOffset StartedLocal => StartedUtc.ToLocalTime();
}

public sealed record AsRunSummary(long Count, long? LastUtcTicks)
{
    private AsRunSummary() : this(0, null) { }

    public DateTimeOffset? LastLocal => LastUtcTicks is { } ticks ? new DateTimeOffset(ticks, TimeSpan.Zero).ToLocalTime() : null;
}

public sealed class AsRunRepository(StudioDatabase database)
{
    public Task AppendAsync(IReadOnlyList<AsRunEntry> entries, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            connection.DefaultTimeout = 1; // Retry at the service level without holding the pending batch in SQLite.
            using var transaction = connection.BeginTransaction();
            const string sql = """
                INSERT INTO as_run(event_id, started_utc_ticks, source, media_id, rundown_id, rundown_item_id, title, artist)
                VALUES (@EventId, @StartedUtcTicks, @Source, @MediaId, @RundownId, @RundownItemId, @Title, @Artist)
                ON CONFLICT(event_id) DO NOTHING;
                """;
            foreach (var entry in entries)
                connection.Execute(new CommandDefinition(sql, entry, transaction, cancellationToken: token));
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return true;
        }, token);

    public Task<AsRunEntry[]> ReadAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<AsRunEntry>(new CommandDefinition("""
            SELECT event_id AS EventId, started_utc_ticks AS StartedUtcTicks, source AS Source, media_id AS MediaId,
                   rundown_id AS RundownId, rundown_item_id AS RundownItemId, title AS Title, artist AS Artist
            FROM as_run
            WHERE started_utc_ticks >= @From AND started_utc_ticks < @Until
            ORDER BY started_utc_ticks, rowid;
            """, new { From = from.UtcTicks, Until = until.UtcTicks }, cancellationToken: token)).ToArray(), token);

    public Task<AsRunSummary> SummarizeAsync(long mediaId, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingle<AsRunSummary>(new CommandDefinition("""
            SELECT COUNT(*) AS Count, MAX(started_utc_ticks) AS LastUtcTicks FROM as_run WHERE media_id = @MediaId;
            """, new { MediaId = mediaId }, cancellationToken: token)), token);
}

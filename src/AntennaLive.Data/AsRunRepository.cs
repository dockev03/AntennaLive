using Dapper;
using AntennaLive.Core;

namespace AntennaLive.Data;

public sealed record AsRunEntry(string EventId, long StartedUtcTicks, string Source, long? MediaId,
    long? RundownId, string? RundownItemId, string Title, string? Artist)
{
    // SQLite reports NULL columns without their declared CLR type.
    private AsRunEntry() : this("", 0, "", null, null, null, "", null) { }

    public DateTimeOffset StartedUtc => new(StartedUtcTicks, TimeSpan.Zero);
    public DateTimeOffset StartedLocal => StartedUtc.ToLocalTime();
    public OnAirDeskOrigin? OnAirDesk { get; init; }
}

public sealed record PendingOnAirDeskPlay(string EventId, long StartedUtcTicks, string RundownId, string ItemId);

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
            {
                int inserted = connection.Execute(new CommandDefinition(sql, entry, transaction, cancellationToken: token));
                if (inserted == 1 && entry.OnAirDesk is { } origin)
                    connection.Execute(new CommandDefinition("""
                        INSERT INTO onair_desk_play(event_id, endpoint, rundown_id, item_id)
                        VALUES (@EventId, @Endpoint, @RundownId, @ItemId)
                        """, new { entry.EventId, origin.Endpoint, origin.RundownId, origin.ItemId }, transaction,
                        cancellationToken: token));
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return true;
        }, token);

    public Task<PendingOnAirDeskPlay?> NextOnAirDeskPlayAsync(string endpoint, CancellationToken token) =>
        database.RunAsync(connection => connection.QueryFirstOrDefault<PendingOnAirDeskPlay>(new CommandDefinition("""
            SELECT play.event_id AS EventId, log.started_utc_ticks AS StartedUtcTicks,
                   play.rundown_id AS RundownId, play.item_id AS ItemId
            FROM onair_desk_play play JOIN as_run log ON log.event_id = play.event_id
            WHERE play.endpoint = @endpoint AND play.rejection IS NULL
            ORDER BY log.rowid LIMIT 1
            """, new { endpoint }, cancellationToken: token)), token);

    public Task CompleteOnAirDeskPlayAsync(string eventId, int? rejection, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            connection.DefaultTimeout = 1;
            return connection.Execute(new CommandDefinition(rejection is null
                ? "DELETE FROM onair_desk_play WHERE event_id = @eventId"
                : "UPDATE onair_desk_play SET rejection = @rejection WHERE event_id = @eventId",
                new { eventId, rejection }, cancellationToken: token));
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

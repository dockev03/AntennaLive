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
    /// <summary>Candidat à la file du portail (POR-05) : jamais relu depuis le journal.</summary>
    public PortalPassage? Portal { get; init; }
}

public sealed record PendingOnAirDeskPlay(string EventId, long StartedUtcTicks, string RundownId, string ItemId);

public sealed record AsRunSummary(long Count, long? LastUtcTicks)
{
    private AsRunSummary() : this(0, null) { }

    public DateTimeOffset? LastLocal => LastUtcTicks is { } ticks ? new DateTimeOffset(ticks, TimeSpan.Zero).ToLocalTime() : null;
}

/// <summary>Diffusion d'un média encore en médiathèque, avec sa catégorie racine et son étiquette FR (STA-01, STA-02).</summary>
public sealed class StatisticsPlay
{
    public string Title { get; set; } = "";
    public string? Artist { get; set; }
    public long? RundownId { get; set; }
    public string? RundownName { get; set; }
    public long? CategoryId { get; set; }
    public bool French { get; set; }
}

public sealed class StatisticsCategory
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class AsRunRepository(StudioDatabase database)
{
    public Task<StatisticsCategory[]> RootCategoriesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<StatisticsCategory>(new CommandDefinition(
            "SELECT id AS Id, name AS Name FROM category WHERE parent_id IS NULL ORDER BY name COLLATE NOCASE",
            cancellationToken: token)).ToArray(), token);

    /// <summary>
    /// La catégorie (remontée à sa racine) et les étiquettes sont celles d'aujourd'hui : étiqueter un titre après coup
    /// corrige aussi le passé.
    /// </summary>
    public Task<StatisticsPlay[]> ReadStatisticsAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<StatisticsPlay>(new CommandDefinition("""
            WITH RECURSIVE tree(id, root) AS (
                SELECT id, id FROM category WHERE parent_id IS NULL
                UNION ALL
                SELECT category.id, tree.root FROM category JOIN tree ON category.parent_id = tree.id
            )
            SELECT log.title AS Title, log.artist AS Artist, log.rundown_id AS RundownId, rundown.name AS RundownName,
                   tree.root AS CategoryId,
                   EXISTS (SELECT 1 FROM media_tag JOIN tag ON tag.id = media_tag.tag_id
                           WHERE media_tag.media_id = media.id AND tag.name_key = @Tag) AS French
            FROM as_run log
            JOIN media ON media.id = log.media_id
                AND NOT EXISTS (SELECT 1 FROM media_portal p WHERE p.media_id = media.id)
            LEFT JOIN tree ON tree.id = media.category_id
            LEFT JOIN rundown ON rundown.id = log.rundown_id
            WHERE log.started_utc_ticks >= @From AND log.started_utc_ticks < @Until
            ORDER BY log.started_utc_ticks, log.rowid
            """, new { From = from.UtcTicks, Until = until.UtcTicks, FrenchTrack.Tag },
            cancellationToken: token)).ToArray(), token);

    /// <summary>Renvoie les événements entrés dans la file du portail.</summary>
    public Task<IReadOnlySet<string>> AppendAsync(IReadOnlyList<AsRunEntry> entries, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            connection.DefaultTimeout = 1; // Retry at the service level without holding the pending batch in SQLite.
            using var transaction = connection.BeginTransaction();
            const string sql = """
                INSERT INTO as_run(event_id, started_utc_ticks, source, media_id, rundown_id, rundown_item_id, title, artist)
                VALUES (@EventId, @StartedUtcTicks, @Source, @MediaId, @RundownId, @RundownItemId, @Title, @Artist)
                ON CONFLICT(event_id) DO NOTHING;
                """;
            var queued = new HashSet<string>();
            foreach (var entry in entries)
            {
                int inserted = connection.Execute(new CommandDefinition(sql, entry, transaction, cancellationToken: token));
                if (inserted == 1 && entry.OnAirDesk is { } origin)
                    connection.Execute(new CommandDefinition("""
                        INSERT INTO onair_desk_play(event_id, endpoint, rundown_id, item_id)
                        VALUES (@EventId, @Endpoint, @RundownId, @ItemId)
                        """, new { entry.EventId, origin.Endpoint, origin.RundownId, origin.ItemId }, transaction,
                        cancellationToken: token));
                if (inserted == 1 && entry.Portal is { } passage &&
                    PortalPlayRepository.Insert(connection, transaction, entry, passage, token))
                    queued.Add(entry.EventId);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return (IReadOnlySet<string>)queued;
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

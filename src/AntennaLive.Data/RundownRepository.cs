using System.Globalization;
using System.Text.Json;
using AntennaLive.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AntennaLive.Data;

public sealed record RundownInfo(long Id, string Name, DateOnly? AirDate, DateTimeOffset ModifiedAt, int Items,
    DateTimeOffset? TargetEndAt = null);

/// <param name="MediaId">Nul pour une ligne spéciale, ou pour un titre qui n'est plus dans la médiathèque.</param>
/// <param name="Title">Titre du média, ou texte d'une ligne spéciale.</param>
/// <param name="StartedAt">Heure réelle de départ ; nulle si la ligne n'est pas encore passée.</param>
/// <param name="Fixed">Heure à laquelle la ligne est calée (CON-14).</param>
public sealed record RundownItem(Guid Id, RundownItemKind Kind, long? MediaId, string Title, string? Artist,
    TimeSpan Duration, RundownTransition Transition, DateTimeOffset? StartedAt, FixedTime? Fixed = null, string? SourcePath = null,
    RundownPriority Priority = RundownPriority.Normal, OnAirDeskOrigin? OnAirDesk = null,
    AdBreakOrigin? AdBreak = null, PortalLineRef? PortalLine = null);

/// <summary>Conducteur chargé depuis le portail (POR-11) : ce qui a été chargé.</summary>
public sealed record PortalRundownLink(Guid PortalId, DateOnly Date, string Fingerprint, IReadOnlyList<Guid> Lines);

/// <summary>Conducteurs enregistrés (CON-16). Une liste de lignes est toujours écrite en entier, dans une transaction.</summary>
public sealed class RundownRepository(StudioDatabase database, TimeProvider time)
{
    public const int MaxNameLength = 80;
    public const int MaxTextLength = 500;
    private const string TimeFormat = "HH:mm:ss";

    private const string InfoSelect = """
        SELECT r.id AS Id, r.name AS Name, r.air_date AS AirDate, r.modified_at AS ModifiedAt,
               (SELECT COUNT(*) FROM rundown_item i WHERE i.rundown_id = r.id) AS Items,
               r.target_end_at AS TargetEndAt
        FROM rundown r
        """;

    private sealed class InfoRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
        public string? AirDate { get; set; }
        public string ModifiedAt { get; set; } = "";
        public long Items { get; set; }
        public string? TargetEndAt { get; set; }

        public RundownInfo ToInfo() => new(Id, Name,
            AirDate is null ? null : DateOnly.ParseExact(AirDate, "yyyy-MM-dd", CultureInfo.InvariantCulture),
            ParseTime(ModifiedAt), (int)Items, TargetEndAt is null ? null : ParseTime(TargetEndAt));
    }

    private sealed class ItemRow
    {
        public string Id { get; set; } = "";
        public long Kind { get; set; }
        public long? MediaId { get; set; }
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public long Transition { get; set; }
        public string? StartedAt { get; set; }
        public int Priority { get; set; }
        public string? FixedTime { get; set; }
        public long? FixedMode { get; set; }
        public string? SourcePath { get; set; }
        public string? OnAirDeskEndpoint { get; set; }
        public string? OnAirDeskRundownId { get; set; }
        public string? OnAirDeskItemId { get; set; }
        public string? AdBreakId { get; set; }
        public string? AdBreakMediaId { get; set; }
        public long? AdBreakPosition { get; set; }
        public string? PortalLineId { get; set; }
        public string? PortalState { get; set; }
        public string? PortalScreenId { get; set; }

        public RundownItem ToItem() => new(Guid.Parse(Id), (RundownItemKind)Kind, MediaId, Title, Artist,
            TimeSpan.FromTicks(DurationTicks), (RundownTransition)Transition, StartedAt is null ? null : ParseTime(StartedAt),
            FixedTime is null ? null : new(TimeOnly.ParseExact(FixedTime, TimeFormat, CultureInfo.InvariantCulture),
                (FixedTimeMode)FixedMode!.Value), SourcePath, (RundownPriority)Priority,
            OnAirDeskEndpoint is { } endpoint && OnAirDeskRundownId is { } rundown && OnAirDeskItemId is { } item
                ? new(endpoint, rundown, item) : null,
            AdBreakId is { } adBreak && AdBreakMediaId is { } sound && AdBreakPosition is { } place
                ? new(Guid.Parse(adBreak), Guid.Parse(sound), (int)place) : null,
            PortalLineId is { } line
                ? new(Guid.Parse(line), PortalState ?? "", PortalScreenId is null ? null : Guid.Parse(PortalScreenId)) : null);
    }

    /// <summary>Les plus récents d'abord, ceux sans date à la fin.</summary>
    public Task<List<RundownInfo>> ListAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<InfoRow>(
            InfoSelect + " ORDER BY r.air_date IS NULL, r.air_date DESC, r.id DESC").Select(row => row.ToInfo()).AsList(), token);

    public Task<RundownInfo?> GetAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => Find(connection, id, null), token);

    public Task<RundownInfo> AddAsync(string name, DateOnly? airDate, CancellationToken token) =>
        database.RunAsync(connection => Find(connection, Insert(connection, name, airDate, null), null)!, token);

    public Task<RundownInfo> ImportAsync(string name, DateOnly? airDate, IReadOnlyList<RundownItem> items, CancellationToken token,
        DateTimeOffset? targetEndAt = null) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            long id = Insert(connection, name, airDate, transaction, targetEndAt);
            Write(connection, id, items, transaction, token);
            var info = Find(connection, id, transaction)!;
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return info;
        }, token);

    public Task<bool> UpdateAsync(long id, string name, DateOnly? airDate, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            UPDATE rundown SET name = @name, air_date = @airDate, modified_at = @now WHERE id = @id
            """, new { id, name = CheckName(name), airDate = Format(airDate), now = Now() }) == 1, token);

    public Task<bool> DeleteAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("DELETE FROM rundown WHERE id = @id", new { id }) == 1, token);

    /// <summary>
    /// Copie un conducteur avec ses lignes, remises à « non jouées ». Nul si l'original n'existe plus. Les écrans publicitaires
    /// ne sont pas copiés : ils viennent toujours du plan (POR-04).
    /// </summary>
    public Task<RundownInfo?> DuplicateAsync(long id, string name, DateOnly? airDate, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (Find(connection, id, transaction) is null)
                return null;
            long copy = Insert(connection, name, airDate, transaction);
            Write(connection, copy, Read(connection, id, transaction)
                .Where(item => item.AdBreak is null)
                .Select(item => item with { Id = Guid.NewGuid(), StartedAt = null, OnAirDesk = null, PortalLine = null }),
                transaction, token);
            var info = Find(connection, copy, transaction);
            transaction.Commit();
            return info;
        }, token);

    public Task<List<RundownItem>> ListItemsAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => Read(connection, id, null), token);

    /// <summary>Crée un conducteur chargé du portail et son lien, d'un bloc.</summary>
    public Task<RundownInfo> ImportPortalAsync(string name, DateOnly date, IReadOnlyList<RundownItem> items,
        PortalRundownLink link, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            long id = Insert(connection, name, date, transaction);
            Write(connection, id, items, transaction, token);
            SaveLink(connection, transaction, id, link);
            var info = Find(connection, id, transaction)!;
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return info;
        }, token);

    public Task SavePortalLinkAsync(long id, PortalRundownLink link, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            SaveLink(connection, transaction, id, link);
            transaction.Commit();
            return true;
        }, token);

    public Task<PortalRundownLink?> GetPortalLinkAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<(string PortalId, string Date, string Fingerprint, string Lines)>(
            "SELECT portal_id, date, fingerprint, line_ids FROM rundown_portal WHERE rundown_id = @id", new { id })
            .Select(row => new PortalRundownLink(Guid.Parse(row.PortalId),
                DateOnly.ParseExact(row.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture), row.Fingerprint,
                JsonSerializer.Deserialize<Guid[]>(row.Lines)!))
            .SingleOrDefault(), token);

    private static void SaveLink(SqliteConnection connection, System.Data.IDbTransaction transaction, long id,
        PortalRundownLink link) =>
        connection.Execute("""
            INSERT OR REPLACE INTO rundown_portal(rundown_id, portal_id, date, fingerprint, line_ids)
            VALUES (@id, @PortalId, @Date, @Fingerprint, @Lines)
            """, new
        {
            id,
            PortalId = link.PortalId.ToString("D"),
            Date = link.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            link.Fingerprint,
            Lines = JsonSerializer.Serialize(link.Lines)
        }, transaction);

    /// <summary>Écrans publicitaires déjà commencés, tous conducteurs confondus (POR-04).</summary>
    public Task<List<Guid>> ListStartedAdBreaksAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<string>(new CommandDefinition("""
            SELECT ad_break_id FROM rundown_item WHERE ad_break_id IS NOT NULL AND started_at IS NOT NULL
            UNION SELECT plan_item_id FROM portal_play WHERE plan_item_id IS NOT NULL
            UNION SELECT item_id FROM portal_started
            """, cancellationToken: token)).Select(Guid.Parse).AsList(), token);

    /// <summary>Écran commencé, gardé même si son conducteur est supprimé (POR-17).</summary>
    public Task SaveStartedAdBreakAsync(Guid screen, DateTimeOffset at, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute(new CommandDefinition("""
            DELETE FROM portal_started WHERE started_utc_ms < @Old;
            INSERT OR IGNORE INTO portal_started(item_id, started_utc_ms) VALUES (@Id, @Now)
            """, new { Id = screen.ToString(), Now = at.ToUnixTimeMilliseconds(), Old = at.AddDays(-7).ToUnixTimeMilliseconds() },
            cancellationToken: token)), token);

    /// <summary>Remplace toutes les lignes. Faux si le conducteur a été supprimé entre-temps.</summary>
    public Task<bool> SaveItemsAsync(long id, IReadOnlyList<RundownItem> items, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (connection.Execute("UPDATE rundown SET modified_at = @now WHERE id = @id", new { id, now = Now() }, transaction) != 1)
                return false;
            connection.Execute("DELETE FROM rundown_item WHERE rundown_id = @id", new { id }, transaction);
            Write(connection, id, items, transaction, token);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return true;
        }, token);

    private static RundownInfo? Find(SqliteConnection connection, long id, SqliteTransaction? transaction) =>
        connection.QuerySingleOrDefault<InfoRow>(InfoSelect + " WHERE r.id = @id", new { id }, transaction)?.ToInfo();

    private long Insert(SqliteConnection connection, string name, DateOnly? airDate, SqliteTransaction? transaction,
        DateTimeOffset? targetEndAt = null) =>
        connection.ExecuteScalar<long>("""
            INSERT INTO rundown(name, air_date, modified_at, target_end_at)
            VALUES (@name, @airDate, @now, @targetEnd) RETURNING id
            """, new
        {
            name = CheckName(name),
            airDate = Format(airDate),
            now = Now(),
            targetEnd = targetEndAt?.ToString("O", CultureInfo.InvariantCulture)
        }, transaction);

    private static List<RundownItem> Read(SqliteConnection connection, long id, SqliteTransaction? transaction) =>
        connection.Query<ItemRow>("""
            SELECT id AS Id, kind AS Kind, media_id AS MediaId, title AS Title, artist AS Artist,
                   duration_ticks AS DurationTicks, transition AS Transition, started_at AS StartedAt,
                   fixed_time AS FixedTime, fixed_mode AS FixedMode, source_path AS SourcePath, priority AS Priority,
                   onair_desk_endpoint AS OnAirDeskEndpoint, onair_desk_rundown_id AS OnAirDeskRundownId,
                   onair_desk_item_id AS OnAirDeskItemId, ad_break_id AS AdBreakId, ad_break_media_id AS AdBreakMediaId,
                   ad_break_position AS AdBreakPosition, portal_line_id AS PortalLineId, portal_state AS PortalState,
                   portal_screen_id AS PortalScreenId
            FROM rundown_item WHERE rundown_id = @id ORDER BY position
            """, new { id }, transaction).Select(row => row.ToItem()).AsList();

    private static void Write(SqliteConnection connection, long id, IEnumerable<RundownItem> items,
        SqliteTransaction transaction, CancellationToken token)
    {
        int position = 0;
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            // Un média supprimé entre-temps laisse la ligne sans média au lieu de refuser tout le conducteur.
            connection.Execute("""
                INSERT INTO rundown_item(id, rundown_id, position, kind, media_id, title, artist, duration_ticks,
                                         transition, started_at, fixed_time, fixed_mode, source_path, priority,
                                         onair_desk_endpoint, onair_desk_rundown_id, onair_desk_item_id,
                                         ad_break_id, ad_break_media_id, ad_break_position,
                                         portal_line_id, portal_state, portal_screen_id)
                VALUES (@ItemId, @id, @position, @Kind, (SELECT id FROM media WHERE id = @MediaId), @Title, @Artist,
                        @Ticks, @Transition, @StartedAt, @FixedTime, @FixedMode, @SourcePath, @Priority,
                        @OnAirDeskEndpoint, @OnAirDeskRundownId, @OnAirDeskItemId,
                        @AdBreakId, @AdBreakMediaId, @AdBreakPosition, @PortalLineId, @PortalState, @PortalScreenId)
                """, new
            {
                ItemId = item.Id.ToString("D"),
                id,
                position = position++,
                Kind = (int)item.Kind,
                item.MediaId,
                item.Title,
                item.Artist,
                item.SourcePath,
                OnAirDeskEndpoint = item.OnAirDesk?.Endpoint,
                OnAirDeskRundownId = item.OnAirDesk?.RundownId,
                OnAirDeskItemId = item.OnAirDesk?.ItemId,
                AdBreakId = item.AdBreak?.ItemId.ToString("D"),
                AdBreakMediaId = item.AdBreak?.MediaId.ToString("D"),
                AdBreakPosition = item.AdBreak?.Position,
                PortalLineId = item.PortalLine?.LineId.ToString("D"),
                PortalState = item.PortalLine?.State,
                PortalScreenId = item.PortalLine?.ScreenId?.ToString("D"),
                Priority = (int)item.Priority,
                item.Duration.Ticks,
                Transition = (int)item.Transition,
                StartedAt = item.StartedAt?.ToString("O", CultureInfo.InvariantCulture),
                FixedTime = item.Fixed?.Time.ToString(TimeFormat, CultureInfo.InvariantCulture),
                FixedMode = (int?)item.Fixed?.Mode
            }, transaction);
        }
    }

    private string Now() => time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture);

    private static string? Format(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.ParseExact(value, "O", CultureInfo.InvariantCulture);

    private static string CheckName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > MaxNameLength)
            throw new ArgumentException("Name too long.", nameof(name));
        return name;
    }
}

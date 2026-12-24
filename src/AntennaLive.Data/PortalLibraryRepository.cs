using System.Text.Json;
using AntennaLive.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AntennaLive.Data;

/// <summary>Un son du portail tel que la médiathèque doit le montrer.</summary>
/// <param name="Path">Copie contrôlée, vide tant qu'il n'y en a pas : le son n'est alors pas lançable.</param>
public sealed record PortalLibraryEntry(PortalSound Sound, string Title, string? Artist, TimeSpan Duration, string Path)
{
    public string Key => Sound.ItemId is { } item ? $"PORTAL:{item:D}:{Sound.Position}" : $"PORTAL:FREE:{Sound.SoundId:D}";
}

/// <summary>Entrées de médiathèque des sons du portail (POR-08). Une entrée reste liée à son élément et à sa place.</summary>
public sealed class PortalLibraryRepository(StudioDatabase database)
{
    /// <summary>Temps pendant lequel une chronique retirée reste visible, grisée, si rien ne l'utilise.</summary>
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private const string Category = "Chroniques";

    private const string Unused = """
        NOT EXISTS (SELECT 1 FROM cart_button b WHERE b.media_id = media.id)
        AND NOT EXISTS (SELECT 1 FROM cartridge_slot s WHERE s.media_id = media.id)
        AND NOT EXISTS (SELECT 1 FROM cartridge_queue q WHERE q.media_id = media.id)
        AND NOT EXISTS (SELECT 1 FROM rundown_item i WHERE i.media_id = media.id)
        """;

    private sealed class Row
    {
        public long MediaId { get; set; }
        public string Key { get; set; } = "";
        public string Path { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Artist { get; set; }
        public long DurationTicks { get; set; }
        public string? PlanItemId { get; set; }
        public long Position { get; set; }
        public string SoundId { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Label { get; set; } = "";
        public string? Intro { get; set; }
        public long? DueAt { get; set; }
        public long? WindowEnd { get; set; }
        public long? ExpiresAt { get; set; }
        public long Active { get; set; }
        public long Strict { get; set; }
        public long HasLoudness { get; set; }

        public PortalSound Sound => new(PlanItemId is null ? null : Guid.Parse(PlanItemId), Guid.Parse(SoundId), (int)Position,
            Kind, Label, Intro, Time(DueAt), Time(WindowEnd), Time(ExpiresAt), Active != 0, Strict != 0);

        private static DateTimeOffset? Time(long? ms) => ms is { } value ? DateTimeOffset.FromUnixTimeMilliseconds(value) : null;
    }

    private const string Select = """
        SELECT media.id AS MediaId, media.path_key AS Key, media.path AS Path, media.title AS Title, media.artist AS Artist,
               media.duration_ticks AS DurationTicks, p.plan_item_id AS PlanItemId, p.position AS Position,
               p.sound_id AS SoundId, p.kind AS Kind, p.item_label AS Label, p.intro AS Intro, p.due_at_ms AS DueAt,
               p.window_end_ms AS WindowEnd, p.expires_at_ms AS ExpiresAt, p.active AS Active, p.strict AS Strict,
               media.loudness_lufs IS NOT NULL AS HasLoudness
        FROM media_portal p JOIN media ON media.id = p.media_id
        """;

    /// <summary>
    /// Met la médiathèque à jour d'après le dernier plan et les conducteurs gardés. Une chronique absente de la liste est
    /// désactivée, jamais supprimée tant qu'elle sert. Les médias <paramref name="busy"/>, en lecture ou en pause, ne sont
    /// pas touchés. Renvoie les médias dont quelque chose a changé, et vrai si un changement attend la fin d'une lecture.
    /// </summary>
    public Task<(IReadOnlyList<long> Changed, bool Deferred)> ApplyAsync(IReadOnlyList<PortalLibraryEntry> entries, IReadOnlySet<long> busy,
        DateTimeOffset now, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            var changed = new List<long>();
            var known = connection.Query<Row>(Select, transaction: transaction).ToDictionary(row => row.Key);
            var listed = new HashSet<string>();
            bool deferred = false;
            long? category = entries.Count == 0 ? null : EnsureCategory(connection, transaction);
            foreach (var entry in entries.DistinctBy(entry => entry.Key))
            {
                token.ThrowIfCancellationRequested();
                listed.Add(entry.Key);
                var sound = entry.Sound;
                long ticks = Math.Max(1, entry.Duration.Ticks);
                if (known.TryGetValue(entry.Key, out var row))
                {
                    if (row.Sound == sound && row.Path == entry.Path && row.Title == entry.Title && row.Artist == entry.Artist)
                        continue;
                    if (busy.Contains(row.MediaId))
                    {
                        deferred = true;
                        continue;
                    }
                    // Autre fichier : les mesures de l'ancien ne valent plus.
                    bool replaced = row.Sound.SoundId != sound.SoundId;
                    connection.Execute("""
                        UPDATE media SET path = @Path, title = @Title, artist = @Artist, duration_ticks = @ticks,
                            loudness_lufs = CASE WHEN @replaced THEN NULL ELSE loudness_lufs END,
                            peak_dbfs = CASE WHEN @replaced THEN NULL ELSE peak_dbfs END
                        WHERE id = @MediaId
                        """, new { entry.Path, entry.Title, entry.Artist, ticks, replaced, row.MediaId }, transaction);
                    Write(connection, transaction, row.MediaId, sound);
                    changed.Add(row.MediaId);
                    continue;
                }
                long id = connection.ExecuteScalar<long>("""
                    INSERT INTO media(path, path_key, title, artist, duration_ticks, category_id, analyzed_revision)
                    VALUES (@Path, @Key, @Title, @Artist, @ticks, @category, 1);
                    SELECT last_insert_rowid();
                    """, new
                {
                    entry.Path,
                    entry.Key,
                    entry.Title,
                    entry.Artist,
                    ticks,
                    category = sound.IsChronicle ? category : null
                }, transaction);
                Write(connection, transaction, id, sound);
                changed.Add(id);
            }

            deferred |= known.Values.Any(row => !listed.Contains(row.Key) && busy.Contains(row.MediaId) &&
                row.PlanItemId is not null && row.Active != 0);
            foreach (var row in known.Values.Where(row => !listed.Contains(row.Key) && !busy.Contains(row.MediaId)))
            {
                // Un son libre reste utilisable par le conducteur du studio qui l'a chargé.
                if (row.PlanItemId is not null && row.Active != 0)
                {
                    connection.Execute("UPDATE media_portal SET active = 0 WHERE media_id = @MediaId", new { row.MediaId },
                        transaction);
                    changed.Add(row.MediaId);
                }
                var since = row.Sound.WindowEnd ?? row.Sound.ExpiresAt;
                if (row.PlanItemId is null || since is null || now - since > Retention)
                    connection.Execute("DELETE FROM media WHERE id = @MediaId AND " + Unused, new { row.MediaId }, transaction);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return ((IReadOnlyList<long>)changed, deferred);
        }, token);

    /// <summary>Ce que le moteur doit savoir de chaque son du portail.</summary>
    public Task<Dictionary<long, PortalGate>> ListGatesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<Row>(Select).ToDictionary(row => row.MediaId,
            row => new PortalGate(row.Sound.Origin, Until(row.Sound), row.Sound.Active && row.Path.Length > 0)), token);

    /// <summary>Dernier instant de départ : péremption du son ou fin de fenêtre, même à la main (contrat studio-v1).</summary>
    private static DateTimeOffset? Until(PortalSound sound) =>
        sound.WindowEnd is { } end && !(sound.ExpiresAt <= end) ? end : sound.ExpiresAt;

    /// <summary>Médias d'une chronique par élément du plan, dans l'ordre des sons.</summary>
    public Task<Dictionary<Guid, long[]>> ListItemMediaAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<Row>(Select + " WHERE p.plan_item_id IS NOT NULL AND p.active = 1")
            .GroupBy(row => Guid.Parse(row.PlanItemId!))
            .ToDictionary(group => group.Key, group => group.OrderBy(row => row.Position).Select(row => row.MediaId).ToArray()),
            token);

    /// <summary>Média d'un son libre, par identifiant de son.</summary>
    public Task<Dictionary<Guid, long>> ListFreeMediaAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<Row>(Select + " WHERE p.plan_item_id IS NULL")
            .ToDictionary(row => Guid.Parse(row.SoundId), row => row.MediaId), token);

    /// <summary>Sons dont la copie sert encore à un conducteur, au cart wall ou à une cartouche.</summary>
    public Task<List<Guid>> ListUsedSoundsAsync(IReadOnlySet<long> busy, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<string>(
            "SELECT p.sound_id FROM media_portal p JOIN media ON media.id = p.media_id " +
            "WHERE (p.active = 1 AND NOT (" + Unused + ")) OR media.id IN (SELECT value FROM json_each(@busy))",
            new { busy = JsonSerializer.Serialize(busy) }).Select(Guid.Parse).ToList(), token);

    /// <summary>Copies encore sans volume mesuré (normalisation à la lecture).</summary>
    public Task<List<(long MediaId, string Path)>> ListUnmeasuredAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<Row>(
            Select + " WHERE p.active = 1 AND media.loudness_lufs IS NULL AND media.path <> ''")
            .Select(row => (row.MediaId, row.Path)).ToList(), token);

    public Task SaveLoudnessAsync(long mediaId, MediaLoudness loudness, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute(
            "UPDATE media SET loudness_lufs = @Lufs, peak_dbfs = @PeakDbfs WHERE id = @mediaId",
            new { mediaId, loudness.Lufs, loudness.PeakDbfs }), token);

    private static void Write(SqliteConnection connection, SqliteTransaction transaction, long id, PortalSound sound) =>
        connection.Execute("""
            INSERT INTO media_portal(media_id, plan_item_id, position, sound_id, kind, item_label, intro, due_at_ms,
                window_end_ms, expires_at_ms, active, strict)
            VALUES (@id, @Item, @Position, @SoundId, @Kind, @Label, @Intro, @DueAt, @WindowEnd, @ExpiresAt, @Active, @Strict)
            ON CONFLICT(media_id) DO UPDATE SET sound_id = excluded.sound_id, kind = excluded.kind,
                item_label = excluded.item_label, intro = excluded.intro, due_at_ms = excluded.due_at_ms,
                window_end_ms = excluded.window_end_ms, expires_at_ms = excluded.expires_at_ms, active = excluded.active,
                strict = excluded.strict
            """, new
        {
            id,
            Item = sound.ItemId?.ToString("D"),
            sound.Position,
            SoundId = sound.SoundId.ToString("D"),
            sound.Kind,
            sound.Label,
            sound.Intro,
            DueAt = sound.DueAt?.ToUnixTimeMilliseconds(),
            WindowEnd = sound.WindowEnd?.ToUnixTimeMilliseconds(),
            ExpiresAt = sound.ExpiresAt?.ToUnixTimeMilliseconds(),
            sound.Active,
            sound.Strict
        }, transaction);

    private static long EnsureCategory(SqliteConnection connection, SqliteTransaction transaction)
    {
        const string find = "SELECT id FROM category WHERE parent_id IS NULL AND name = @Category COLLATE NOCASE";
        if (connection.ExecuteScalar<long?>(find, new { Category }, transaction) is { } id)
            return id;
        connection.Execute("INSERT INTO category(name, color) VALUES (@Category, '#70D6FF')", new { Category }, transaction);
        return connection.ExecuteScalar<long>(find, new { Category }, transaction);
    }
}

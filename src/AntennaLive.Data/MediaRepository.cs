using System.Data;
using System.Text.Json;
using AntennaLive.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AntennaLive.Data;

public enum MediaRelinkResult
{
    Saved,
    Changed,
    PathInUse,
    MarkersOutsideFile,
    InvalidFile
}

/// <param name="BpmHint">Tempo saisi, sinon celui du tag : il tranche l'octave de la grille (AUD-17).</param>
public sealed record PendingAnalysis(long Id, string Path, long Revision, long? BpmHint = null);

/// <summary>Ce qu'une passe d'analyse relit du fichier en plus de l'audio (MED-21, MED-22).</summary>
public sealed record EmbeddedMedia(string? Isrc, string? Label, byte[]? Cover, bool French = false);

/// <summary>Chemin, artiste et titre d'un média déjà connu : de quoi repérer un doublon probable à l'import (MED-23).</summary>
public sealed record MediaIdentityRow(string Path, string? Artist, string Title);

public sealed class MediaRepository(StudioDatabase database)
{
    private const string Select = """
        SELECT id, path, title, artist, album, year, genre,
               duration_ticks AS DurationTicks, category_id AS CategoryId,
               id AS MediaId, cue_in_ticks AS CueIn, intro_end_ticks AS IntroEnd, segue_ticks AS Segue,
               outro_start_ticks AS OutroStart, fade_out_ticks AS FadeOut, cue_out_ticks AS CueOut,
               id AS AnalysisId, intro_loop AS IntroLoop, loudness_lufs AS LoudnessLufs, peak_dbfs AS PeakDbfs,
               analyzed_duration_ticks AS AnalyzedDurationTicks, leading_silence_ticks AS LeadingSilenceTicks,
               trailing_silence_ticks AS TrailingSilenceTicks,
               id AS TagMediaId, (SELECT json_group_array(tag.name ORDER BY tag.name_key)
                FROM media_tag JOIN tag ON tag.id = media_tag.tag_id
                WHERE media_tag.media_id = media.id) AS TagsJson,
               track_number AS TrackNumber, track_count AS TrackCount,
               disc_number AS DiscNumber, disc_count AS DiscCount, album_artist AS AlbumArtist,
               composer AS Composer, bpm AS Bpm, comment AS Comment,
               isrc AS Isrc, label AS Label, bpm_manual AS BpmManual, bpm_detected AS BpmDetected,
               valid_from AS ValidFrom, valid_to AS ValidTo, work_id AS WorkId,
               beat_bpm AS BeatBpm, beat_anchor_ticks AS BeatAnchorTicks, beat_confidence AS BeatConfidence,
               beat_manual_bpm AS BeatManualBpm, beat_manual_anchor_ticks AS BeatManualAnchorTicks,
               (SELECT json_object('ItemId', p.plan_item_id, 'SoundId', p.sound_id, 'Position', p.position, 'Kind', p.kind,
                    'Label', p.item_label, 'Intro', p.intro, 'DueAt', p.due_at_ms, 'WindowEnd', p.window_end_ms,
                    'ExpiresAt', p.expires_at_ms, 'Active', p.active, 'Strict', p.strict)
                FROM media_portal p WHERE p.media_id = media.id) AS PortalJson
        FROM media
        """;

    /// <summary>Écarte les sons du portail : ni doublons, ni export, ni génération, ni synchronisation.</summary>
    internal const string Local = "NOT EXISTS (SELECT 1 FROM media_portal p WHERE p.media_id = media.id)";

    public Task<List<MediaItem>> ListAsync(CancellationToken token) =>
        QueryAsync(" WHERE " + Local + " ORDER BY title COLLATE NOCASE, id", null, token);

    /// <summary>Chroniques du portail (POR-08), grisées comprises, dans l'ordre prévu.</summary>
    public Task<List<MediaItem>> ListChroniclesAsync(CancellationToken token) =>
        QueryAsync("""
             JOIN media_portal chronicle ON chronicle.media_id = media.id AND chronicle.plan_item_id IS NOT NULL
            ORDER BY chronicle.due_at_ms, chronicle.plan_item_id, chronicle.position
            """, null, token);

    public Task<List<MediaIdentityRow>> ListIdentitiesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<MediaIdentityRow>(
            "SELECT path, artist, title FROM media WHERE artist IS NOT NULL AND " + Local).AsList(), token);

    public Task<List<MediaItem>> ListByIdAsync(int limit, CancellationToken token) =>
        QueryAsync(" WHERE " + Local + " ORDER BY id LIMIT @limit", new { limit }, token);

    /// <summary>Les médias encore présents parmi ces identifiants, sans ordre garanti.</summary>
    public Task<List<MediaItem>> FindAsync(IReadOnlyCollection<long> ids, CancellationToken token) =>
        QueryAsync(" WHERE id IN (SELECT value FROM json_each(@ids))", new { ids = JsonSerializer.Serialize(ids) }, token);

    private const string MatchPaths = " WHERE path_key IN (SELECT value FROM json_each(@paths))";

    public Task<List<MediaItem>> FindPathsAsync(IReadOnlyCollection<string> paths, CancellationToken token) =>
        QueryAsync(MatchPaths, new { paths = PathKeys(paths) }, token);

    public Task<HashSet<string>> KnownPathsAsync(IReadOnlyCollection<string> paths, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<string>("SELECT path FROM media" + MatchPaths,
            new { paths = PathKeys(paths) }).ToHashSet(StringComparer.OrdinalIgnoreCase), token);

    private static string PathKeys(IReadOnlyCollection<string> paths) =>
        JsonSerializer.Serialize(paths.Select(path => path.ToUpperInvariant()));

    private Task<List<MediaItem>> QueryAsync(string clause, object? parameters, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<MediaItem, MarkerRow, AnalysisRow, TagRow, MediaItem>(Select + clause,
            (item, row, analysis, tags) => item with
            {
                Markers = row.Markers,
                Validity = ReadValidity(tags.ValidFrom, tags.ValidTo),
                IntroLoop = analysis.IntroLoop != 0,
                Loudness = new(analysis.LoudnessLufs, analysis.PeakDbfs),
                AutoCues = analysis.AutoCues,
                TrackNumber = tags.TrackNumber,
                TrackCount = tags.TrackCount,
                DiscNumber = tags.DiscNumber,
                DiscCount = tags.DiscCount,
                AlbumArtist = tags.AlbumArtist,
                Composer = tags.Composer,
                Bpm = tags.Bpm,
                Comment = tags.Comment,
                Isrc = tags.Isrc,
                Label = tags.Label,
                BpmManual = tags.BpmManual,
                BpmDetected = tags.BpmDetected,
                WorkId = tags.WorkId,
                DetectedGrid = BeatGrid.FromStored(tags.BeatBpm, tags.BeatAnchorTicks),
                GridConfidence = tags.BeatConfidence,
                ManualGrid = BeatGrid.FromStored(tags.BeatManualBpm, tags.BeatManualAnchorTicks),
                Tags = tags.Names,
                Portal = ReadPortal(tags.PortalJson)
            }, parameters, splitOn: "MediaId,AnalysisId,TagMediaId").AsList(), token);

    private sealed record MarkerRow(long MediaId, long? CueIn, long? IntroEnd, long? Segue,
        long? OutroStart, long? FadeOut, long? CueOut)
    {
        public PlaybackMarkers Markers =>
            new(ToTime(CueIn), ToTime(IntroEnd), ToTime(Segue), ToTime(OutroStart), ToTime(FadeOut), ToTime(CueOut));

        private static TimeSpan? ToTime(long? ticks) => ticks is long value ? TimeSpan.FromTicks(value) : null;
    }

    // Les dernières mesures enregistrées restent appliquées pendant une nouvelle analyse : le niveau ne saute pas.
    private sealed record AnalysisRow(long AnalysisId, long IntroLoop, double? LoudnessLufs, double? PeakDbfs,
        long? AnalyzedDurationTicks, long? LeadingSilenceTicks, long? TrailingSilenceTicks)
    {
        public AutoCues AutoCues =>
            AnalyzedDurationTicks is long duration && LeadingSilenceTicks is long leading && TrailingSilenceTicks is long trailing
                ? AutoCues.FromSilences(TimeSpan.FromTicks(duration), TimeSpan.FromTicks(leading), TimeSpan.FromTicks(trailing))
                : default;
    }

    public Task<Dictionary<long, MediaValidity>> ListValidityAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<ValidityRow>("""
            SELECT id AS Id, valid_from AS ValidFrom, valid_to AS ValidTo
            FROM media WHERE valid_from IS NOT NULL OR valid_to IS NOT NULL
            """).ToDictionary(row => row.Id, row => ReadValidity(row.ValidFrom, row.ValidTo)), token);

    public Task SaveValidityAsync(long id, MediaValidity validity, CancellationToken token)
    {
        if (!validity.IsOrdered)
            throw new ArgumentException("The end must be on or after the start.", nameof(validity));
        return database.RunAsync(connection => connection.Execute("""
            UPDATE media SET valid_from = @from, valid_to = @to WHERE id = @id
            """, new { id, from = validity.From?.DayNumber, to = validity.To?.DayNumber }), token);
    }

    private static MediaValidity ReadValidity(long? from, long? to) =>
        new(from is long start ? DateOnly.FromDayNumber((int)start) : null,
            to is long end ? DateOnly.FromDayNumber((int)end) : null);

    private sealed record PortalRow(Guid? ItemId, Guid SoundId, int Position, string Kind, string Label, string? Intro,
        long? DueAt, long? WindowEnd, long? ExpiresAt, int Active, int Strict);

    private static PortalSound? ReadPortal(string? json)
    {
        if (json is null || JsonSerializer.Deserialize<PortalRow>(json) is not { } row)
            return null;
        return new(row.ItemId, row.SoundId, row.Position, row.Kind, row.Label, row.Intro, Time(row.DueAt), Time(row.WindowEnd),
            Time(row.ExpiresAt), row.Active != 0, row.Strict != 0);

        static DateTimeOffset? Time(long? ms) => ms is { } value ? DateTimeOffset.FromUnixTimeMilliseconds(value) : null;
    }

    private sealed record ValidityRow(long Id, long? ValidFrom, long? ValidTo);

    private sealed class TagRow
    {
        public long? ValidFrom { get; set; }
        public long? ValidTo { get; set; }
        public string? TagsJson { get; set; }
        public long? TrackNumber { get; set; }
        public long? TrackCount { get; set; }
        public long? DiscNumber { get; set; }
        public long? DiscCount { get; set; }
        public string? AlbumArtist { get; set; }
        public string? Composer { get; set; }
        public long? Bpm { get; set; }
        public string? Comment { get; set; }
        public string? Isrc { get; set; }
        public string? Label { get; set; }
        public long? BpmManual { get; set; }
        public long? BpmDetected { get; set; }
        public long? WorkId { get; set; }
        public double? BeatBpm { get; set; }
        public long? BeatAnchorTicks { get; set; }
        public double? BeatConfidence { get; set; }
        public double? BeatManualBpm { get; set; }
        public long? BeatManualAnchorTicks { get; set; }
        public string? PortalJson { get; set; }

        public IReadOnlyList<string> Names => TagsJson is null or "[]"
            ? [] : Array.AsReadOnly(JsonSerializer.Deserialize<string[]>(TagsJson)!);
    }

    public Task<bool> SaveTagsAsync(long id, IEnumerable<string> names, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (!ReplaceTags(connection, transaction, id, names, token))
                return false;

            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return true;
        }, token);

    /// <summary>
    /// Ajoute ou retire une même étiquette sur une sélection (STA-02), sans toucher aux autres. Renvoie le nombre de
    /// médias réellement modifiés.
    /// </summary>
    public Task<int> SetTagAsync(IReadOnlyList<long> ids, string name, bool present, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            int changed = 0;
            string key = name.Trim().Normalize().ToUpperInvariant();
            foreach (long id in ids)
            {
                token.ThrowIfCancellationRequested();
                changed += present ? AddTag(connection, transaction, id, name)
                    : connection.Execute(
                        "DELETE FROM media_tag WHERE media_id = @id AND tag_id = (SELECT id FROM tag WHERE name_key = @key)",
                        new { id, key }, transaction);
            }
            connection.Execute("DELETE FROM tag WHERE NOT EXISTS (SELECT 1 FROM media_tag WHERE tag_id = tag.id)",
                transaction: transaction);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return changed;
        }, token);

    private static int AddTag(SqliteConnection connection, IDbTransaction transaction, long id, string name)
    {
        var tag = new { id, name = name.Trim().Normalize(), key = name.Trim().Normalize().ToUpperInvariant() };
        connection.Execute("INSERT INTO tag(name, name_key) VALUES (@name, @key) ON CONFLICT(name_key) DO NOTHING",
            tag, transaction);
        return connection.Execute("""
            INSERT OR IGNORE INTO media_tag(media_id, tag_id)
            SELECT media.id, tag.id FROM media JOIN tag ON tag.name_key = @key WHERE media.id = @id
            """, tag, transaction);
    }

    private static bool ReplaceTags(SqliteConnection connection, IDbTransaction transaction, long id,
        IEnumerable<string> names, CancellationToken token)
    {
        if (connection.ExecuteScalar<long?>("SELECT id FROM media WHERE id = @id", new { id }, transaction) is null)
            return false;

        connection.Execute("DELETE FROM media_tag WHERE media_id = @id", new { id }, transaction);
        var tags = names.Select(name => name.Trim().Normalize())
            .Where(name => name.Length > 0)
            .Select(name => new { id, name, key = name.ToUpperInvariant() })
            .DistinctBy(tag => tag.key);
        foreach (var tag in tags)
        {
            token.ThrowIfCancellationRequested();
            connection.Execute("""
                INSERT INTO tag(name, name_key) VALUES (@name, @key) ON CONFLICT(name_key) DO NOTHING;
                INSERT INTO media_tag(media_id, tag_id) SELECT @id, id FROM tag WHERE name_key = @key;
                """, tag, transaction);
        }
        connection.Execute("DELETE FROM tag WHERE NOT EXISTS (SELECT 1 FROM media_tag WHERE tag_id = tag.id)",
            transaction: transaction);
        return true;
    }

    /// <summary>
    /// Applique les changements d'un CSV (MED-24) en une seule transaction : tout ou rien. Renvoie les identifiants
    /// modifiés ; un média supprimé entre l'aperçu et l'application est simplement ignoré.
    /// </summary>
    public Task<IReadOnlyList<long>> ApplyCsvAsync(IReadOnlyList<MediaCsvUpdate> updates, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            var applied = new List<long>();
            foreach (var update in updates)
            {
                token.ThrowIfCancellationRequested();
                bool changed = connection.Execute("""
                    UPDATE media SET title = COALESCE(@Title, title), artist = COALESCE(@Artist, artist),
                        album = COALESCE(@Album, album), album_artist = COALESCE(@AlbumArtist, album_artist),
                        composer = COALESCE(@Composer, composer), year = COALESCE(@Year, year),
                        genre = COALESCE(@Genre, genre), category_id = COALESCE(@CategoryId, category_id),
                        isrc = COALESCE(@Isrc, isrc), label = COALESCE(@Label, label),
                        bpm_manual = COALESCE(@Bpm, bpm_manual)
                    WHERE id = @Id
                    """, update, transaction) == 1;
                if (changed && update.Tags is not null)
                    ReplaceTags(connection, transaction, update.Id, update.Tags, token);
                if (changed)
                    applied.Add(update.Id);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return (IReadOnlyList<long>)applied;
        }, token);

    public Task<bool> SaveMarkersAsync(MediaItem item, PlaybackMarkers markers, CancellationToken token) =>
        SaveMarkersAsync(item, markers, item.IntroLoop, token);

    /// <summary>Marqueurs manuels et boucle d'intro (MED-09), ignorée sans fin d'intro.</summary>
    public Task<bool> SaveMarkersAsync(MediaItem item, PlaybackMarkers markers, bool introLoop, CancellationToken token)
    {
        if (markers != default && !markers.Fits(item.Duration))
            throw new ArgumentOutOfRangeException(nameof(markers));
        introLoop &= markers.IntroEnd is not null; // Sans fin d'intro, rien à boucler.

        return database.RunAsync(connection => connection.Execute("""
            UPDATE media SET cue_in_ticks = @CueIn, intro_end_ticks = @IntroEnd, segue_ticks = @Segue,
                outro_start_ticks = @OutroStart, fade_out_ticks = @FadeOut, cue_out_ticks = @CueOut,
                intro_loop = @IntroLoop
            WHERE id = @Id AND duration_ticks = @DurationTicks
            """, new
        {
            item.Id,
            IntroLoop = introLoop,
            item.DurationTicks,
            CueIn = markers.CueIn?.Ticks,
            IntroEnd = markers.IntroEnd?.Ticks,
            Segue = markers.Segue?.Ticks,
            OutroStart = markers.OutroStart?.Ticks,
            FadeOut = markers.FadeOut?.Ticks,
            CueOut = markers.CueOut?.Ticks
        }) == 1, token);
    }

    /// <summary>
    /// Tags venus de la médiathèque AzuraCast (AZC-03, ADR-39) : titre, artiste, album et genre seulement, jamais les
    /// marqueurs, la catégorie ni l'analyse. Faux si rien n'a changé.
    /// </summary>
    public Task<bool> UpdateTagsAsync(long id, string title, string? artist, string? album, string? genre,
        CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            UPDATE media SET title = @title, artist = @artist, album = @album, genre = @genre
            WHERE id = @id AND (title IS NOT @title OR artist IS NOT @artist OR album IS NOT @album OR genre IS NOT @genre)
            """, new { id, title, artist, album, genre }) == 1, token);

    /// <summary>Forme d'onde enregistrée à l'analyse (un octet de crête par 100 ms), lue à la demande : jamais dans la liste.</summary>
    public Task<byte[]?> WaveformAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<byte[]?>(
            "SELECT waveform FROM media WHERE id = @id", new { id }), token);

    public Task<MediaRelinkResult> RelinkAsync(long id, string previousPath, string path,
        TimeSpan duration, CancellationToken token) => database.RunAsync(connection =>
    {
        using var transaction = connection.BeginTransaction();
        var existing = connection.QuerySingleOrDefault<MarkerRow>("""
            SELECT id AS MediaId, cue_in_ticks AS CueIn, intro_end_ticks AS IntroEnd, segue_ticks AS Segue,
                   outro_start_ticks AS OutroStart, fade_out_ticks AS FadeOut, cue_out_ticks AS CueOut
            FROM media WHERE id = @id AND path = @previousPath
            """, new { id, previousPath }, transaction);
        if (existing is null)
            return MediaRelinkResult.Changed;
        if (!existing.Markers.Fits(duration))
            return MediaRelinkResult.MarkersOutsideFile;

        var key = path.ToUpperInvariant();
        if (connection.ExecuteScalar<long?>("SELECT id FROM media WHERE path_key = @key", new { key }, transaction)
            is not null)
            return MediaRelinkResult.PathInUse;

        connection.Execute("""
            UPDATE media SET path = @path, path_key = @key, duration_ticks = @durationTicks,
                revision = revision + 1, analysis_failed = 0, loudness_lufs = NULL, peak_dbfs = NULL,
                analyzed_duration_ticks = NULL, leading_silence_ticks = NULL, trailing_silence_ticks = NULL,
                waveform = NULL
            WHERE id = @id
            """, new { id, path, key, durationTicks = duration.Ticks }, transaction);
        token.ThrowIfCancellationRequested();
        transaction.Commit();
        return MediaRelinkResult.Saved;
    }, token);

    public Task SaveBatchAsync(IReadOnlyList<MediaItem> items, CancellationToken token) =>
        WriteBatchAsync(items, false, token);

    public Task<int> AddNewBatchAsync(IReadOnlyList<MediaItem> items, CancellationToken token) =>
        WriteBatchAsync(items, true, token);

    private Task<int> WriteBatchAsync(IReadOnlyList<MediaItem> items, bool newOnly, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            int saved = 0;
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                // Re-reading tags must never undo a manual classification.
                saved += connection.Execute("""
                    INSERT INTO media(path, path_key, title, artist, album, year, genre, duration_ticks, category_id,
                        track_number, track_count, disc_number, disc_count, album_artist, composer, bpm, comment, isrc, label)
                    VALUES (@Path, @Key, @Title, @Artist, @Album, @Year, @Genre, @DurationTicks, @CategoryId,
                        @TrackNumber, @TrackCount, @DiscNumber, @DiscCount, @AlbumArtist, @Composer, @Bpm, @Comment, @Isrc, @Label)
                    """ + (newOnly ? " ON CONFLICT(path_key) DO NOTHING" : """
                     ON CONFLICT(path_key) DO UPDATE SET
                        path=excluded.path, title=excluded.title, artist=excluded.artist, album=excluded.album,
                        year=excluded.year, genre=excluded.genre, duration_ticks=excluded.duration_ticks,
                        track_number=excluded.track_number, track_count=excluded.track_count,
                        disc_number=excluded.disc_number, disc_count=excluded.disc_count,
                        album_artist=excluded.album_artist, composer=excluded.composer, bpm=excluded.bpm,
                        comment=excluded.comment, isrc=excluded.isrc, label=excluded.label,
                        cue_in_ticks=CASE WHEN cue_in_ticks < excluded.duration_ticks THEN cue_in_ticks END,
                        intro_end_ticks=CASE WHEN intro_end_ticks < excluded.duration_ticks THEN intro_end_ticks END,
                        segue_ticks=CASE WHEN segue_ticks < excluded.duration_ticks THEN segue_ticks END,
                        outro_start_ticks=CASE WHEN outro_start_ticks < excluded.duration_ticks THEN outro_start_ticks END,
                        fade_out_ticks=CASE WHEN fade_out_ticks < excluded.duration_ticks THEN fade_out_ticks END,
                        cue_out_ticks=CASE WHEN cue_out_ticks <= excluded.duration_ticks THEN cue_out_ticks END,
                        revision=media.revision + 1
                    """), new
                {
                    item.Path,
                    Key = item.Path.ToUpperInvariant(),
                    item.Title,
                    item.Artist,
                    item.Album,
                    item.Year,
                    item.Genre,
                    item.DurationTicks,
                    item.TrackNumber,
                    item.TrackCount,
                    item.DiscNumber,
                    item.DiscCount,
                    item.AlbumArtist,
                    item.Composer,
                    item.Bpm,
                    item.Comment,
                    item.Isrc,
                    item.Label,
                    item.CategoryId
                }, transaction);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return saved;
        }, token);

    public Task<List<PendingAnalysis>> PendingAnalysisAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PendingRow>("""
            SELECT id AS Id, path AS Path, revision AS Revision, COALESCE(bpm_manual, bpm) AS BpmHint FROM media
            WHERE revision <> analyzed_revision AND NOT EXISTS (SELECT 1 FROM media_portal p WHERE p.media_id = media.id)
            ORDER BY id LIMIT 32
            """).Select(row => new PendingAnalysis(row.Id, row.Path, row.Revision, row.BpmHint)).ToList(), token);

    // Une expression nulle n'a pas de type pour SQLite : le constructeur du record ne peut pas la recevoir.
    private sealed class PendingRow
    {
        public long Id { get; set; }
        public string Path { get; set; } = "";
        public long Revision { get; set; }
        public long? BpmHint { get; set; }
    }

    public Task SaveAnalysisAsync(PendingAnalysis item, AudioAnalysis? analysis, CancellationToken token) =>
        SaveAnalysisAsync(item, analysis, null, token);

    /// <summary>
    /// Enregistre l'analyse d'une révision, puis ce que la même passe a relu du fichier (MED-21, MED-22) : la pochette
    /// remplace la précédente, l'ISRC et le label ne comblent que les champs vides (une saisie manuelle n'est jamais
    /// écrasée). Un fichier annoncé en français reçoit l'étiquette FR (STA-02) à sa première analyse seulement, pour
    /// ne pas revenir sur un retrait à la main. Rien n'est écrit si la révision a changé entre-temps.
    /// </summary>
    public Task SaveAnalysisAsync(PendingAnalysis item, AudioAnalysis? analysis, EmbeddedMedia? embedded,
        CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            bool first = connection.ExecuteScalar<long>("SELECT COUNT(*) FROM media WHERE id = @Id AND analyzed_revision = 0",
                new { item.Id }, transaction) == 1;
            int saved = connection.Execute("""
                UPDATE media SET analyzed_revision = @Revision, analysis_failed = @Failed,
                    loudness_lufs = @LoudnessLufs, analyzed_duration_ticks = @DurationTicks,
                    leading_silence_ticks = @LeadingSilenceTicks, trailing_silence_ticks = @TrailingSilenceTicks,
                    waveform = @Waveform, peak_dbfs = @PeakDbfs, bpm_detected = @Bpm,
                    beat_bpm = @BeatBpm, beat_anchor_ticks = @BeatAnchorTicks, beat_confidence = @BeatConfidence,
                    isrc = COALESCE(isrc, @Isrc), label = COALESCE(label, @Label)
                WHERE id = @Id AND revision = @Revision AND analyzed_revision <> @Revision
                """, new
            {
                item.Id,
                item.Revision,
                Failed = analysis is null,
                LoudnessLufs = analysis?.LoudnessLufs,
                DurationTicks = analysis?.DurationTicks,
                LeadingSilenceTicks = analysis?.LeadingSilenceTicks,
                TrailingSilenceTicks = analysis?.TrailingSilenceTicks,
                Waveform = analysis?.Waveform,
                PeakDbfs = analysis?.PeakDbfs,
                Bpm = analysis?.Bpm,
                BeatBpm = analysis?.Beats?.Grid.Bpm,
                BeatAnchorTicks = analysis?.Beats?.Grid.Anchor.Ticks,
                BeatConfidence = analysis?.Beats?.Confidence,
                Isrc = embedded?.Isrc,
                Label = embedded?.Label
            }, transaction);
            if (saved == 1 && embedded is not null)
            {
                connection.Execute("DELETE FROM media_cover WHERE media_id = @Id", new { item.Id }, transaction);
                if (embedded.Cover is { Length: > 0 } cover)
                    connection.Execute("INSERT INTO media_cover(media_id, image) VALUES (@Id, @cover)",
                        new { item.Id, cover }, transaction);
            }
            if (saved == 1 && first && embedded?.French == true)
                AddTag(connection, transaction, item.Id, FrenchTrack.Tag);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return saved;
        }, token);

    /// <summary>Miniature de pochette (MED-21), lue à la demande : jamais dans la liste.</summary>
    public Task<byte[]?> CoverAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<byte[]?>(
            "SELECT image FROM media_cover WHERE media_id = @id", new { id }), token);

    /// <summary>ISRC, label et compositeur saisis à la main (MED-22). Faux si le média n'existe plus.</summary>
    public Task<bool> SaveRightsAsync(long id, string? isrc, string? label, string? composer, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            UPDATE media SET isrc = @isrc, label = @label, composer = @composer WHERE id = @id
            """, new { id, isrc = Blank(isrc), label = Blank(label), composer = Blank(composer) }) == 1, token);

    /// <summary>Tempo saisi ou détecté à la demande (MED-20) ; <c>null</c> le retire et rend la main au tag.</summary>
    public Task<bool> SaveBpmAsync(long id, long? bpm, CancellationToken token)
    {
        if (bpm is <= 0 or > 999)
            throw new ArgumentOutOfRangeException(nameof(bpm));
        return database.RunAsync(connection => connection.Execute(
            "UPDATE media SET bpm_manual = @bpm WHERE id = @id", new { id, bpm }) == 1, token);
    }

    /// <summary>
    /// Grille réglée à la main (AUD-17) ; <c>null</c> rend la main à la grille détectée. <paramref name="imposedBpm"/>
    /// devient le BPM imposé (MED-20) dans la même écriture, <c>null</c> le laisse tel quel. Faux si le média n'existe plus.
    /// </summary>
    public Task<bool> SaveBeatGridAsync(long id, BeatGrid? grid, long? imposedBpm, CancellationToken token)
    {
        if (imposedBpm is <= 0 or > 999)
            throw new ArgumentOutOfRangeException(nameof(imposedBpm));
        return database.RunAsync(connection => connection.Execute("""
            UPDATE media SET beat_manual_bpm = @bpm, beat_manual_anchor_ticks = @anchor,
                bpm_manual = COALESCE(@imposedBpm, bpm_manual)
            WHERE id = @id
            """, new { id, bpm = grid?.Bpm, anchor = grid?.Anchor.Ticks, imposedBpm }) == 1, token);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// Relance l'analyse de toute la médiathèque (seuil de silence changé). Une analyse en cours au mauvais seuil ne
    /// peut plus s'enregistrer. Les mesures précédentes restent lues jusqu'à la nouvelle.
    /// </summary>
    public Task ReanalyzeAllAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("UPDATE media SET revision = revision + 1"), token);

    public Task AssignAsync(IReadOnlyList<long> ids, long? categoryId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (long id in ids)
            {
                token.ThrowIfCancellationRequested();
                connection.Execute("UPDATE media SET category_id = @categoryId WHERE id = @id",
                    new { id, categoryId }, transaction);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return true;
        }, token);
}

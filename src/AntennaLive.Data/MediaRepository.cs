using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

public sealed record PendingAnalysis(long Id, string Path, long Revision);

public sealed class MediaRepository(StudioDatabase database)
{
    public Task<List<MediaItem>> ListAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<MediaItem>("""
            SELECT id, path, title, artist, album, year, genre,
                   duration_ticks AS DurationTicks, category_id AS CategoryId
            FROM media ORDER BY title COLLATE NOCASE, id
            """).AsList(), token);

    public Task SaveBatchAsync(IReadOnlyList<MediaItem> items, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                // Re-reading tags must never undo a manual classification.
                connection.Execute("""
                    INSERT INTO media(path, path_key, title, artist, album, year, genre, duration_ticks, category_id)
                    VALUES (@Path, @Key, @Title, @Artist, @Album, @Year, @Genre, @DurationTicks, @CategoryId)
                    ON CONFLICT(path_key) DO UPDATE SET
                        path=excluded.path, title=excluded.title, artist=excluded.artist, album=excluded.album,
                        year=excluded.year, genre=excluded.genre, duration_ticks=excluded.duration_ticks,
                        revision=media.revision + 1
                    """, new
                {
                    item.Path,
                    Key = item.Path.ToUpperInvariant(),
                    item.Title,
                    item.Artist,
                    item.Album,
                    item.Year,
                    item.Genre,
                    item.DurationTicks,
                    item.CategoryId
                }, transaction);
            }
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return true;
        }, token);

    public Task<List<PendingAnalysis>> PendingAnalysisAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PendingAnalysis>("""
            SELECT id, path, revision FROM media
            WHERE revision <> analyzed_revision ORDER BY id LIMIT 32
            """).AsList(), token);

    public Task SaveAnalysisAsync(PendingAnalysis item, AudioAnalysis? analysis, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            UPDATE media SET analyzed_revision = @Revision, analysis_failed = @Failed,
                loudness_lufs = @LoudnessLufs, analyzed_duration_ticks = @DurationTicks,
                leading_silence_ticks = @LeadingSilenceTicks, trailing_silence_ticks = @TrailingSilenceTicks,
                waveform = @Waveform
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
            Waveform = analysis?.Waveform
        }), token);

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

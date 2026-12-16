using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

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
                        year=excluded.year, genre=excluded.genre, duration_ticks=excluded.duration_ticks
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

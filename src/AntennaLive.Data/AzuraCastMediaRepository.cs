using Dapper;

namespace AntennaLive.Data;

/// <summary>
/// Titre de la médiathèque AzuraCast tel qu'il a été lu (AZC-03, ADR-39). Les cues restent dans le sens d'AzuraCast :
/// <see cref="FadeOutTicks"/> est compté depuis la fin du fichier, les autres depuis le début. <see cref="MediaId"/> est le
/// titre local rattaché ; <see cref="Removed"/> dit que le titre n'est plus dans AzuraCast.
/// </summary>
public sealed record AzuraCastMediaRow(long Id, string Station, string UniqueId, long RemoteId, string Path, string Title,
    string? Artist, string? Album, string? Genre, long? LengthTicks, long? CueInTicks, long? CueOutTicks, long? FadeOutTicks,
    long? CrossStartNextTicks, long? MediaId = null, bool Removed = false);

/// <summary>Bilan d'une mise à jour de la copie : titres nouveaux, déjà connus et retirés d'AzuraCast.</summary>
public sealed record AzuraCastSnapshotResult(int Added, int Kept, int Removed);

public sealed class AzuraCastMediaRepository(StudioDatabase database)
{
    private const string Select = """
        SELECT id, station, unique_id AS UniqueId, remote_id AS RemoteId, path, title, artist, album, genre,
               length_ticks AS LengthTicks, cue_in_ticks AS CueInTicks, cue_out_ticks AS CueOutTicks,
               fade_out_ticks AS FadeOutTicks, cross_start_next_ticks AS CrossStartNextTicks, media_id AS MediaId,
               removed
        FROM azuracast_media
        """;

    public Task<List<AzuraCastMediaRow>> ListAsync(string station, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<DbRow>(Select + " WHERE station = @station ORDER BY title COLLATE NOCASE, id",
            new { station }).Select(row => row.ToRow()).AsList(), token);

    public Task<AzuraCastMediaRow?> GetAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<DbRow>(Select + " WHERE id = @id", new { id })?.ToRow(), token);

    /// <summary>
    /// Remplace la copie d'une station par une lecture complète d'AzuraCast, dans une transaction : un titre est reconnu par
    /// son identifiant unique, garde son rattachement, et un titre absent de la lecture est marqué retiré, jamais effacé.
    /// </summary>
    public Task<AzuraCastSnapshotResult> ReplaceSnapshotAsync(string station, IReadOnlyList<AzuraCastMediaRow> items,
        DateTimeOffset seenAt, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            string seen = seenAt.UtcDateTime.ToString("O");
            int added = 0, kept = 0;
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                bool known = connection.ExecuteScalar<long>(
                    "SELECT COUNT(*) FROM azuracast_media WHERE station = @station AND unique_id = @UniqueId",
                    new { station, item.UniqueId }, transaction) > 0;
                connection.Execute("""
                    INSERT INTO azuracast_media(station, unique_id, remote_id, path, title, artist, album, genre, length_ticks,
                        cue_in_ticks, cue_out_ticks, fade_out_ticks, cross_start_next_ticks, removed, seen_at)
                    VALUES (@station, @UniqueId, @RemoteId, @Path, @Title, @Artist, @Album, @Genre, @LengthTicks,
                        @CueInTicks, @CueOutTicks, @FadeOutTicks, @CrossStartNextTicks, 0, @seen)
                    ON CONFLICT(station, unique_id) DO UPDATE SET
                        remote_id = excluded.remote_id, path = excluded.path, title = excluded.title,
                        artist = excluded.artist, album = excluded.album, genre = excluded.genre,
                        length_ticks = excluded.length_ticks, cue_in_ticks = excluded.cue_in_ticks,
                        cue_out_ticks = excluded.cue_out_ticks, fade_out_ticks = excluded.fade_out_ticks,
                        cross_start_next_ticks = excluded.cross_start_next_ticks, removed = 0, seen_at = excluded.seen_at
                    """, new
                {
                    station,
                    item.UniqueId,
                    item.RemoteId,
                    item.Path,
                    item.Title,
                    item.Artist,
                    item.Album,
                    item.Genre,
                    item.LengthTicks,
                    item.CueInTicks,
                    item.CueOutTicks,
                    item.FadeOutTicks,
                    item.CrossStartNextTicks,
                    seen
                }, transaction);
                if (known)
                    kept++;
                else
                    added++;
            }
            token.ThrowIfCancellationRequested();
            int removed = connection.Execute(
                "UPDATE azuracast_media SET removed = 1 WHERE station = @station AND seen_at <> @seen AND removed = 0",
                new { station, seen }, transaction);
            transaction.Commit();
            return new AzuraCastSnapshotResult(added, kept, removed);
        }, token);

    /// <summary>
    /// Rattache (ou détache, <paramref name="mediaId"/> nul) un titre AzuraCast. Un titre local ne sert qu'à un seul titre
    /// AzuraCast par station : un ancien rattachement au même titre local est défait.
    /// </summary>
    public Task<bool> LinkAsync(long id, long? mediaId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            if (mediaId is not null)
                connection.Execute("""
                    UPDATE azuracast_media SET media_id = NULL
                    WHERE media_id = @mediaId AND id <> @id
                      AND station = (SELECT station FROM azuracast_media WHERE id = @id)
                    """, new { id, mediaId }, transaction);
            bool done = connection.Execute("UPDATE azuracast_media SET media_id = @mediaId WHERE id = @id",
                new { id, mediaId }, transaction) == 1;
            transaction.Commit();
            return done;
        }, token);

    /// <summary>Efface de la copie les titres retirés d'AzuraCast ; les titres locaux rattachés restent dans la médiathèque.</summary>
    public Task<int> PurgeRemovedAsync(string station, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute(
            "DELETE FROM azuracast_media WHERE station = @station AND removed = 1", new { station }), token);

    private sealed record DbRow(long Id, string Station, string UniqueId, long RemoteId, string Path, string Title,
        string? Artist, string? Album, string? Genre, long? LengthTicks, long? CueInTicks, long? CueOutTicks,
        long? FadeOutTicks, long? CrossStartNextTicks, long? MediaId, long Removed)
    {
        public AzuraCastMediaRow ToRow() => new(Id, Station, UniqueId, RemoteId, Path, Title, Artist, Album, Genre,
            LengthTicks, CueInTicks, CueOutTicks, FadeOutTicks, CrossStartNextTicks, MediaId, Removed != 0);
    }
}

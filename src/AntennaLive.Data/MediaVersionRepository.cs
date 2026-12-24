using System.Text.Json;
using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

/// <summary>Doublons écartés (MED-23) et regroupement des versions d'une même œuvre (MED-27).</summary>
public sealed class MediaVersionRepository(StudioDatabase database)
{
    /// <summary>Ce qu'il faut pour comparer les titres, lu d'un bloc : la forme d'onde ne passe jamais par la liste des médias.</summary>
    public Task<List<DuplicateCandidate>> DuplicateCandidatesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<DuplicateCandidate>("""
            SELECT id, artist, title, duration_ticks AS DurationTicks, waveform FROM media
            WHERE NOT EXISTS (SELECT 1 FROM media_portal p WHERE p.media_id = media.id)
            """).AsList(), token);

    public Task<List<VersionCandidate>> VersionCandidatesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<VersionCandidate>("""
            SELECT id, artist, title, work_id AS WorkId FROM media
            WHERE NOT EXISTS (SELECT 1 FROM media_portal p WHERE p.media_id = media.id)
            """).AsList(), token);

    public Task<HashSet<(long, long)>> NotDuplicatesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<NotDuplicateRow>(
            "SELECT media_a AS MediaA, media_b AS MediaB FROM media_not_duplicate")
            .Select(row => (row.MediaA, row.MediaB)).ToHashSet(), token);

    private sealed record NotDuplicateRow(long MediaA, long MediaB);

    private sealed record FoundRow(long Id, long? WorkId);

    /// <summary>Écarte tous les couples de ces titres ; ils ne seront plus signalés ensemble.</summary>
    public Task MarkNotDuplicateAsync(IReadOnlyList<long> ids, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (long a in ids)
                foreach (long b in ids.Where(b => b > a))
                {
                    token.ThrowIfCancellationRequested();
                    connection.Execute("""
                        INSERT OR IGNORE INTO media_not_duplicate(media_a, media_b)
                        SELECT @a, @b WHERE EXISTS (SELECT 1 FROM media WHERE id = @a) AND EXISTS (SELECT 1 FROM media WHERE id = @b)
                        """, new { a, b }, transaction);
                }
            transaction.Commit();
            return 0;
        }, token);

    /// <summary>
    /// Regroupe ces titres comme versions d'une même œuvre ; les œuvres déjà existantes de la sélection sont fusionnées.
    /// Retourne l'identifiant de l'œuvre, ou <c>null</c> s'il reste moins de deux titres existants.
    /// </summary>
    public Task<long?> GroupAsync(IReadOnlyCollection<long> ids, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            string json = JsonSerializer.Serialize(ids);
            using var transaction = connection.BeginTransaction();
            var found = connection.Query<FoundRow>(
                "SELECT id, work_id AS WorkId FROM media WHERE id IN (SELECT value FROM json_each(@json))",
                new { json }, transaction).ToList();
            if (found.Count < 2)
                return (long?)null;
            var works = found.Select(item => item.WorkId).OfType<long>().Distinct().Order().ToList();
            long target = works.Count > 0
                ? works[0]
                : connection.ExecuteScalar<long>("INSERT INTO media_work DEFAULT VALUES; SELECT last_insert_rowid()", transaction: transaction);
            token.ThrowIfCancellationRequested();
            connection.Execute("""
                UPDATE media SET work_id = @target
                WHERE id IN (SELECT value FROM json_each(@json)) OR work_id IN (SELECT value FROM json_each(@works))
                """, new { target, json, works = JsonSerializer.Serialize(works) }, transaction);
            DeleteUnusedWorks(connection, transaction);
            transaction.Commit();
            return target;
        }, token);

    /// <summary>Sort ces titres de leur œuvre ; une œuvre qui n'a plus qu'un titre disparaît.</summary>
    public Task UngroupAsync(IReadOnlyCollection<long> ids, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            connection.Execute("UPDATE media SET work_id = NULL WHERE id IN (SELECT value FROM json_each(@json))",
                new { json = JsonSerializer.Serialize(ids) }, transaction);
            connection.Execute("""
                UPDATE media SET work_id = NULL WHERE work_id IN
                    (SELECT work_id FROM media WHERE work_id IS NOT NULL GROUP BY work_id HAVING COUNT(*) < 2)
                """, transaction: transaction);
            DeleteUnusedWorks(connection, transaction);
            transaction.Commit();
            return 0;
        }, token);

    private static void DeleteUnusedWorks(System.Data.IDbConnection connection, System.Data.IDbTransaction transaction) =>
        connection.Execute("""
            DELETE FROM media_work WHERE id NOT IN (SELECT work_id FROM media WHERE work_id IS NOT NULL)
            """, transaction: transaction);
}

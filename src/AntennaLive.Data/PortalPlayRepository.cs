using AntennaLive.Core;
using Dapper;
using Microsoft.Data.Sqlite;

namespace AntennaLive.Data;

/// <summary>Passage à envoyer au portail, joint à son entrée du journal (POR-05).</summary>
/// <param name="AdBreak">Son du plan ; nul pour un titre, gardé seulement s'il est de la catégorie Musiques.</param>
public sealed record PortalPassage(string Address, string Session, string Source, AdBreakOrigin? AdBreak);

public sealed record PortalPlayProgress(string EventId, long HeardMs, bool Ended);

/// <summary>Passage terminé, prêt à partir.</summary>
public sealed class PendingPortalPlay
{
    public string EventId { get; set; } = "";
    public long StartedUtcMs { get; set; }
    public long HeardMs { get; set; }
    public string? PlanItemId { get; set; }
    public string? MediaId { get; set; }
    public int? MediaPosition { get; set; }
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Isrc { get; set; }
    public string Source { get; set; } = "";
}

/// <param name="Pending">Passages terminés à envoyer à l'adresse associée.</param>
/// <param name="Rejected">Refusés par cette adresse, gardés mais plus renvoyés.</param>
/// <param name="Elsewhere">Terminés, en attente pour une autre adresse : une confirmation est nécessaire.</param>
public readonly record struct PortalPlayCounts(int Pending, int Rejected, int Elsewhere);

/// <summary>File des passages réels du portail (POR-05, ADR-86).</summary>
public sealed class PortalPlayRepository(StudioDatabase database)
{
    private const string MusicCategory = "Musiques";

    /// <summary>Dans la transaction du journal. Faux si le titre n'est pas de la catégorie Musiques.</summary>
    internal static bool Insert(SqliteConnection connection, SqliteTransaction transaction, AsRunEntry entry,
        PortalPassage passage, CancellationToken token)
    {
        // Le portail limite l'ISRC à 15 caractères : plus long, il n'est pas un ISRC et ferait refuser tout le passage.
        const string music = """
            WITH RECURSIVE up(parent_id, name) AS (
                SELECT category.parent_id, category.name FROM category JOIN media ON media.category_id = category.id
                WHERE media.id = @MediaId
                UNION ALL
                SELECT category.parent_id, category.name FROM category JOIN up ON category.id = up.parent_id
            )
            INSERT INTO portal_play(event_id, address, session, started_utc_ms, title, artist, isrc, source)
            SELECT @EventId, @Address, @Session, @StartedUtcMs, @Title, @Artist,
                   CASE WHEN length(isrc) BETWEEN 1 AND 15 THEN isrc END, @Source
            FROM media WHERE id = @MediaId
              AND EXISTS (SELECT 1 FROM up WHERE parent_id IS NULL AND name = @MusicCategory COLLATE NOCASE)
            """;
        const string adBreak = """
            INSERT INTO portal_play(event_id, address, session, started_utc_ms, plan_item_id, media_id, media_position, source)
            VALUES (@EventId, @Address, @Session, @StartedUtcMs, @PlanItemId, @SoundId, @Position, @Source)
            """;
        return connection.Execute(new CommandDefinition(passage.AdBreak is null ? music : adBreak, new
        {
            entry.EventId,
            passage.Address,
            passage.Session,
            StartedUtcMs = entry.StartedUtc.ToUnixTimeMilliseconds(),
            entry.MediaId,
            entry.Title,
            Artist = entry.Artist ?? "",
            passage.Source,
            MusicCategory,
            PlanItemId = passage.AdBreak?.ItemId.ToString("D"),
            SoundId = passage.AdBreak?.MediaId.ToString("D"),
            passage.AdBreak?.Position
        }, transaction, cancellationToken: token)) == 1;
    }

    public Task ProgressAsync(IReadOnlyList<PortalPlayProgress> progress, CancellationToken token) =>
        WriteAsync("UPDATE portal_play SET heard_ms = @HeardMs, ended = @Ended WHERE event_id = @EventId AND ended = 0",
            progress, token);

    /// <summary>
    /// Passages d'une exécution précédente, coupés par un arrêt brutal : terminés à la dernière position écrite, oubliés
    /// si aucune ne l'a été. <paramref name="session"/> protège ceux de l'exécution en cours.
    /// </summary>
    public Task RecoverAsync(string session, CancellationToken token) => WriteAsync("""
        DELETE FROM portal_play WHERE ended = 0 AND heard_ms IS NULL AND session <> @session;
        UPDATE portal_play SET ended = 1 WHERE ended = 0 AND session <> @session;
        """, new { session }, token);

    public Task<PendingPortalPlay[]> ListPendingAsync(string address, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PendingPortalPlay>(new CommandDefinition("""
            SELECT event_id AS EventId, started_utc_ms AS StartedUtcMs, heard_ms AS HeardMs, plan_item_id AS PlanItemId,
                   media_id AS MediaId, media_position AS MediaPosition, title AS Title, artist AS Artist, isrc AS Isrc,
                   source AS Source
            FROM portal_play WHERE address = @address AND ended = 1 AND rejection IS NULL
            ORDER BY started_utc_ms, rowid LIMIT 500
            """, new { address }, cancellationToken: token)).ToArray(), token);

    /// <summary>Accusé reçu : le passage quitte la file. Refus définitif : il y reste, avec son code, sans repartir.</summary>
    public Task CompleteAsync(string eventId, string address, int? rejection, CancellationToken token) =>
        WriteAsync(rejection is null
            ? "DELETE FROM portal_play WHERE event_id = @eventId AND address = @address"
            : "UPDATE portal_play SET rejection = @rejection WHERE event_id = @eventId AND address = @address",
            new { eventId, address, rejection }, token);

    public Task<PortalPlayCounts> CountAsync(string address, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var (pending, rejected, elsewhere) = connection.QuerySingle<(int, int, int)>(new CommandDefinition("""
                SELECT COUNT(CASE WHEN address = @address AND rejection IS NULL THEN 1 END),
                       COUNT(CASE WHEN address = @address AND rejection IS NOT NULL THEN 1 END),
                       COUNT(CASE WHEN address <> @address AND rejection IS NULL THEN 1 END)
                FROM portal_play WHERE ended = 1
                """, new { address }, cancellationToken: token));
            return new PortalPlayCounts(pending, rejected, elsewhere);
        }, token);

    /// <summary>L'utilisateur confirme : les passages d'une autre adresse partiront vers <paramref name="address"/>.</summary>
    public Task RedirectAsync(string address, CancellationToken token) => WriteAsync(
        "UPDATE portal_play SET address = @address WHERE address <> @address AND ended = 1 AND rejection IS NULL",
        new { address }, token);

    private Task WriteAsync(string sql, object parameters, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            connection.DefaultTimeout = 1;
            using var transaction = connection.BeginTransaction();
            int rows = connection.Execute(new CommandDefinition(sql, parameters, transaction, cancellationToken: token));
            transaction.Commit();
            return rows;
        }, token);
}

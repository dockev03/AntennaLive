using Dapper;

namespace AntennaLive.Data;

/// <summary>Marqueur prêt à partir.</summary>
public sealed class PendingPortalMarker
{
    public string EventId { get; set; } = "";
    public long AtUtcMs { get; set; }
    public string? Label { get; set; }
}

public sealed class PortalSeen
{
    public string MessageId { get; set; } = "";
    public bool Sent { get; set; }
}

/// <param name="Elsewhere">Prêts, en attente pour une autre adresse : une confirmation est nécessaire.</param>
public readonly record struct PortalMarkerCounts(int Pending, int Rejected, int Elsewhere);

/// <summary>Accusés « Vu » (POR-13) et file des marqueurs (POR-15), ADR-89 et ADR-90.</summary>
public sealed class PortalNoticeRepository(StudioDatabase database)
{
    /// <summary>Longueur gardée par le portail pour un libellé.</summary>
    public const int MaxLabel = 200;

    public Task AddSeenAsync(Guid message, string address, DateTimeOffset windowEnd, CancellationToken token) => ExecuteAsync("""
        INSERT OR IGNORE INTO portal_seen(message_id, address, window_end_ms) VALUES (@id, @address, @end)
        """, new { id = message.ToString("D"), address, end = windowEnd.ToUnixTimeMilliseconds() }, token);

    public Task<PortalSeen[]> ListSeenAsync(string address, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PortalSeen>(new CommandDefinition(
            "SELECT message_id AS MessageId, sent AS Sent FROM portal_seen WHERE address = @address",
            new { address }, cancellationToken: token)).ToArray(), token);

    /// <summary>Accusé reçu, ou message inconnu du portail : plus d'envoi.</summary>
    public Task CompleteSeenAsync(Guid message, CancellationToken token) =>
        ExecuteAsync("UPDATE portal_seen SET sent = 1 WHERE message_id = @id", new { id = message.ToString("D") }, token);

    /// <summary>Fenêtre finie et accusé envoyé : le message ne peut plus revenir.</summary>
    public Task PurgeSeenAsync(DateTimeOffset now, CancellationToken token) => ExecuteAsync(
        "DELETE FROM portal_seen WHERE sent = 1 AND window_end_ms < @now", new { now = now.ToUnixTimeMilliseconds() }, token);

    public Task AddMarkerAsync(Guid id, string address, string session, DateTimeOffset at, CancellationToken token) =>
        ExecuteAsync("""
            INSERT INTO portal_marker(event_id, address, session, at_utc_ms) VALUES (@id, @address, @session, @at)
            """, new { id = id.ToString("D"), address, session, at = at.ToUnixTimeMilliseconds() }, token);

    /// <summary>Libellé validé ou abandonné : une seule fois, le corps envoyé ne change plus ensuite.</summary>
    public Task ReleaseMarkerAsync(Guid id, string? label, CancellationToken token) => ExecuteAsync(
        "UPDATE portal_marker SET label = @label, ready = 1 WHERE event_id = @id AND ready = 0",
        new { id = id.ToString("D"), label }, token);

    /// <summary>Saisie coupée par un arrêt de l'application : le marqueur part sans libellé.</summary>
    public Task RecoverMarkersAsync(string session, CancellationToken token) =>
        ExecuteAsync("UPDATE portal_marker SET ready = 1 WHERE ready = 0 AND session <> @session", new { session }, token);

    public Task<PendingPortalMarker[]> ListPendingMarkersAsync(string address, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<PendingPortalMarker>(new CommandDefinition("""
            SELECT event_id AS EventId, at_utc_ms AS AtUtcMs, label AS Label FROM portal_marker
            WHERE address = @address AND ready = 1 AND rejection IS NULL ORDER BY at_utc_ms, rowid LIMIT 500
            """, new { address }, cancellationToken: token)).ToArray(), token);

    public Task CompleteMarkerAsync(string eventId, int? rejection, CancellationToken token) => ExecuteAsync(
        rejection is null
            ? "DELETE FROM portal_marker WHERE event_id = @eventId"
            : "UPDATE portal_marker SET rejection = @rejection WHERE event_id = @eventId",
        new { eventId, rejection }, token);

    public Task<PortalMarkerCounts> CountMarkersAsync(string address, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var (pending, rejected, elsewhere) = connection.QuerySingle<(int, int, int)>(new CommandDefinition("""
                SELECT COUNT(CASE WHEN address = @address AND rejection IS NULL THEN 1 END),
                       COUNT(CASE WHEN address = @address AND rejection IS NOT NULL THEN 1 END),
                       COUNT(CASE WHEN address <> @address AND rejection IS NULL THEN 1 END)
                FROM portal_marker WHERE ready = 1
                """, new { address }, cancellationToken: token));
            return new PortalMarkerCounts(pending, rejected, elsewhere);
        }, token);

    public Task RedirectMarkersAsync(string address, CancellationToken token) => ExecuteAsync(
        "UPDATE portal_marker SET address = @address WHERE address <> @address AND rejection IS NULL", new { address }, token);

    private Task ExecuteAsync(string sql, object parameters, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute(new CommandDefinition(sql, parameters, cancellationToken: token)), token);
}

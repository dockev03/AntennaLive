using Dapper;

namespace AntennaLive.Data;

/// <summary>Tablette appairée (ANI-10) : une seule page du cart wall, et une échéance sauf accord d'un Admin.</summary>
public sealed record RemoteDevice(long Id, string Name, string TokenHash, long PageId, long CreatedUtcTicks, long? ExpiresUtcTicks)
{
    // SQLite reports NULL columns without their declared CLR type.
    private RemoteDevice() : this(0, "", "", 0, 0, null) { }

    public DateTimeOffset CreatedUtc => new(CreatedUtcTicks, TimeSpan.Zero);
    public DateTimeOffset? ExpiresUtc => ExpiresUtcTicks is { } ticks ? new(ticks, TimeSpan.Zero) : null;
}

public sealed class RemoteDeviceRepository(StudioDatabase database)
{
    public const int MaxNameLength = 40;

    /// <summary>Retire les accès échus, puis rend les autres.</summary>
    public Task<RemoteDevice[]> ListAsync(DateTimeOffset now, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            connection.Execute(new CommandDefinition("DELETE FROM remote_device WHERE expires_utc_ticks <= @now",
                new { now = now.UtcTicks }, cancellationToken: token));
            return connection.Query<RemoteDevice>(new CommandDefinition("""
                SELECT id AS Id, name AS Name, token_hash AS TokenHash, page_id AS PageId,
                       created_utc_ticks AS CreatedUtcTicks, expires_utc_ticks AS ExpiresUtcTicks
                FROM remote_device ORDER BY id
                """, cancellationToken: token)).ToArray();
        }, token);

    /// <summary>Faux si la page n'existe plus : le contrôle et l'ajout se font dans la même instruction.</summary>
    public Task<bool> AddAsync(string name, string tokenHash, long pageId, DateTimeOffset created, DateTimeOffset? expires,
        CancellationToken token)
    {
        name = name.Trim();
        if (name.Length is 0 or > MaxNameLength)
            throw new ArgumentOutOfRangeException(nameof(name));
        return database.RunAsync(connection => connection.Execute(new CommandDefinition("""
            INSERT INTO remote_device(name, token_hash, page_id, created_utc_ticks, expires_utc_ticks)
            SELECT @name, @tokenHash, id, @created, @expires FROM cart_page WHERE id = @pageId
            """, new { name, tokenHash, pageId, created = created.UtcTicks, expires = expires?.UtcTicks },
            cancellationToken: token)) == 1, token);
    }

    public Task<bool> RemoveAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute(new CommandDefinition(
            "DELETE FROM remote_device WHERE id = @id", new { id }, cancellationToken: token)) == 1, token);
}

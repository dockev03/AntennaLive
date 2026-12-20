using System.Text.Json;
using Dapper;

namespace AntennaLive.Data;

/// <summary>Profil proposé à l'ouverture (PER-08) : son nom et s'il est protégé par un code.</summary>
public sealed record AccessProfile(long Id, string Name, bool HasCode);

/// <summary>
/// Codes d'accès (PER-08, ADR-56). Seuls des hash salés (<c>AccessCode.Hash</c>) passent ici : le code Admin est un réglage,
/// celui d'un animateur une colonne de son profil. Aucune valeur n'est journalisée.
/// </summary>
public sealed class AccessRepository(StudioDatabase database)
{
    internal const string AdminKey = "access.admin.v1";

    public Task<List<AccessProfile>> ListProfilesAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<(long Id, string Name, long HasCode)>("""
            SELECT id, name, access_code IS NOT NULL FROM presenter ORDER BY position, id
            """).Select(row => new AccessProfile(row.Id, row.Name, row.HasCode != 0)).AsList(), token);

    public Task<string?> GetPresenterCodeAsync(long presenterId, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<string>(
            "SELECT access_code FROM presenter WHERE id = @presenterId", new { presenterId }), token);

    /// <summary>Faux si le profil n'existe plus. Un hash nul retire le code.</summary>
    public Task<bool> SetPresenterCodeAsync(long presenterId, string? hash, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute(
            "UPDATE presenter SET access_code = @hash WHERE id = @presenterId", new { presenterId, hash }) == 1, token);

    public Task<string?> GetAdminCodeAsync(CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var json = connection.QuerySingleOrDefault<string>("SELECT value FROM setting WHERE key = @AdminKey", new { AdminKey });
            if (json is null)
                return null;
            try
            {
                return JsonSerializer.Deserialize<string>(json);
            }
            catch (JsonException)
            {
                return null;
            }
        }, token);

    public Task SetAdminCodeAsync(string hash, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            INSERT INTO setting(key, value) VALUES (@AdminKey, @json)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value
            """, new { AdminKey, json = JsonSerializer.Serialize(hash) }), token);

    public Task ClearAdminCodeAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("DELETE FROM setting WHERE key = @AdminKey", new { AdminKey }), token);
}

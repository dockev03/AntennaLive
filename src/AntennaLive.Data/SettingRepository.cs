using Dapper;

namespace AntennaLive.Data;

/// <summary>Non-sensitive JSON settings only. Secrets must be protected before storage.</summary>
public sealed class SettingRepository(StudioDatabase database)
{
    public Task SetAsync(string key, string json, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("""
            INSERT INTO setting(key, value) VALUES (@key, @json)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value
            """, new { key, json }), token);

    public Task<string?> GetAsync(string key, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<string>(
            "SELECT value FROM setting WHERE key = @key", new { key }), token);
}

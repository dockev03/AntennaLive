using Dapper;

namespace AntennaLive.Data;

public sealed record Category(long Id, long? ParentId, string Name, string? Color);

public sealed class CategoryRepository(StudioDatabase database)
{
    public Task<long> AddAsync(string name, long? parentId, string? color, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingle<long>("""
            INSERT INTO category(name, parent_id, color) VALUES (@name, @parentId, @color)
            RETURNING id
            """, new { name, parentId, color }), token);

    public Task<Category?> GetAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<Category>(
            "SELECT id, parent_id AS ParentId, name, color FROM category WHERE id = @id", new { id }), token);
}

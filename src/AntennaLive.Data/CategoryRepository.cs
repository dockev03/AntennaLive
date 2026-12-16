using Dapper;

namespace AntennaLive.Data;

public sealed record Category(long Id, long? ParentId, string Name, string? Color);

public sealed class CategoryRepository(StudioDatabase database)
{
    private const string Select = "SELECT id, parent_id AS ParentId, name, color FROM category";

    public Task<Category?> GetAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<Category>(
            Select + " WHERE id = @id", new { id }), token);

    public Task<List<Category>> ListAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<Category>(
            Select + " ORDER BY name COLLATE NOCASE").AsList(), token);

    public Task<long> AddAsync(string name, long? parentId, string? color, CancellationToken token) =>
        SaveAsync(null, parentId, name, color, token);

    public Task UpdateAsync(long id, string name, string color, CancellationToken token) =>
        SaveAsync(id, null, name, color, token);

    private Task<long> SaveAsync(long? id, long? parentId, string name, string? color, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            name = name.Trim();
            if (color is not null && (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit)))
                throw new ArgumentException("Expected #RRGGBB.", nameof(color));

            using var transaction = connection.BeginTransaction();
            var categories = connection.Query<Category>(Select, transaction: transaction).AsList();
            if (id.HasValue)
                parentId = categories.Single(c => c.Id == id).ParentId;
            else if (parentId.HasValue && categories.Any(c => c.Id == parentId && c.ParentId.HasValue))
                throw new ArgumentException("Expected a root category.", nameof(parentId));

            if (categories.Any(c => c.Id != id && c.ParentId == parentId &&
                string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("Duplicate category.", nameof(name));

            long savedId = connection.QuerySingle<long>(id.HasValue
                ? "UPDATE category SET name = @name, color = @color WHERE id = @id RETURNING id"
                : "INSERT INTO category(name, parent_id, color) VALUES (@name, @parentId, @color) RETURNING id",
                new { id, name, parentId, color }, transaction);
            token.ThrowIfCancellationRequested();
            transaction.Commit();
            return savedId;
        }, token);

    public Task DeleteAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("DELETE FROM category WHERE id = @id", new { id }), token);
}

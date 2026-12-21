using AntennaLive.Core;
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

    /// <summary>Profils propres de toutes les catégories (AUD-14), nul = hérité.</summary>
    public Task<List<CategoryProcessingRow>> ListProcessingAsync(CancellationToken token) =>
        database.RunAsync(connection => ReadProcessing(connection), token);

    /// <summary>Profil effectif du titre (AUD-14), par sa catégorie et ses parentes. Aucun si le titre est inconnu.</summary>
    public Task<ProcessingProfile> ResolveMediaProcessingAsync(long mediaId, CancellationToken token) =>
        database.RunAsync(connection =>
        {
            var categoryId = connection.QuerySingleOrDefault<long?>(
                "SELECT category_id FROM media WHERE id = @mediaId", new { mediaId });
            return categoryId is null ? ProcessingProfile.None
                : CategoryProcessing.Resolve(ReadProcessing(connection), categoryId);
        }, token);

    /// <summary>Nul : la catégorie reprend le profil de sa parente (Aucun pour une catégorie racine).</summary>
    public Task SetProcessingAsync(long id, ProcessingProfile? profile, CancellationToken token)
    {
        if (profile is { } value && !Enum.IsDefined(value))
            throw new ArgumentOutOfRangeException(nameof(profile));
        return database.RunAsync(connection => connection.Execute(
            "UPDATE category SET processing = @processing WHERE id = @id",
            new { id, processing = (int?)profile }), token);
    }

    private static List<CategoryProcessingRow> ReadProcessing(System.Data.IDbConnection connection) =>
        connection.Query<(long Id, long? ParentId, long? Processing)>(
                "SELECT id, parent_id, processing FROM category")
            .Select(row => new CategoryProcessingRow(row.Id, row.ParentId, (ProcessingProfile?)row.Processing))
            .AsList();

    public Task DeleteAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("DELETE FROM category WHERE id = @id", new { id }), token);
}

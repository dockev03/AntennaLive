using AntennaLive.Core;
using Dapper;

namespace AntennaLive.Data;

/// <summary>Filtres de médiathèque sauvegardés (MED-25) : un nom unique (sans tenir compte de la casse) par recherche.</summary>
public sealed class MediaFilterRepository(StudioDatabase database)
{
    private sealed record Row(long Id, string Name, string Criteria);

    /// <summary>Par ordre alphabétique ; un enregistrement illisible est ignoré.</summary>
    public Task<IReadOnlyList<MediaFilter>> ListAsync(CancellationToken token) =>
        database.RunAsync<IReadOnlyList<MediaFilter>>(connection =>
            connection.Query<Row>("SELECT id, name, criteria FROM media_filter ORDER BY name COLLATE NOCASE").AsList()
                .Select(row => MediaFilterCriteria.FromJson(row.Criteria) is { } criteria ? new MediaFilter(row.Id, row.Name, criteria) : null)
                .OfType<MediaFilter>().ToArray(), token);

    /// <summary>Crée le filtre, ou remplace les critères de celui qui porte déjà ce nom.</summary>
    public Task<MediaFilter> SaveAsync(string name, MediaFilterCriteria criteria, CancellationToken token)
    {
        name = name.Trim();
        if (name.Length is 0 or > MediaFilterCriteria.MaxNameLength)
            throw new ArgumentOutOfRangeException(nameof(name));

        return database.RunAsync(connection =>
        {
            long id = connection.ExecuteScalar<long>("""
                INSERT INTO media_filter(name, criteria) VALUES (@name, @json)
                ON CONFLICT(name) DO UPDATE SET criteria = excluded.criteria
                RETURNING id
                """, new { name, json = criteria.ToJson() });
            return new MediaFilter(id, connection.ExecuteScalar<string>("SELECT name FROM media_filter WHERE id = @id", new { id })!, criteria);
        }, token);
    }

    public Task<bool> DeleteAsync(long id, CancellationToken token) =>
        database.RunAsync(connection => connection.Execute("DELETE FROM media_filter WHERE id = @id", new { id }) > 0, token);
}

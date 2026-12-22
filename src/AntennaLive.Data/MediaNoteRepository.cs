using Dapper;

namespace AntennaLive.Data;

/// <summary>Notes animateur par titre (MED-14) : un texte libre par média, absent quand il est vide.</summary>
public sealed class MediaNoteRepository(StudioDatabase database)
{
    public const int MaxLength = 4000;

    public Task<string?> GetAsync(long mediaId, CancellationToken token) =>
        database.RunAsync(connection => connection.QuerySingleOrDefault<string>(
            "SELECT text FROM media_note WHERE media_id = @mediaId", new { mediaId }), token);

    /// <summary>Toutes les notes, par identifiant de média (OAD-14).</summary>
    public Task<Dictionary<long, string>> ListAsync(CancellationToken token) =>
        database.RunAsync(connection => connection.Query<(long Id, string Text)>("SELECT media_id, text FROM media_note")
            .ToDictionary(note => note.Id, note => note.Text), token);

    /// <summary>Faux si le média n'existe plus. Un texte vide supprime la note.</summary>
    public Task<bool> SaveAsync(long mediaId, string? text, CancellationToken token)
    {
        text = text?.Trim();
        if (text is { Length: > MaxLength })
            throw new ArgumentOutOfRangeException(nameof(text));

        return database.RunAsync(connection =>
        {
            if (connection.ExecuteScalar<long?>("SELECT id FROM media WHERE id = @mediaId", new { mediaId }) is null)
                return false;
            if (string.IsNullOrEmpty(text))
                connection.Execute("DELETE FROM media_note WHERE media_id = @mediaId", new { mediaId });
            else
                connection.Execute("""
                    INSERT INTO media_note(media_id, text) VALUES (@mediaId, @text)
                    ON CONFLICT(media_id) DO UPDATE SET text = excluded.text
                    """, new { mediaId, text });
            return true;
        }, token);
    }
}

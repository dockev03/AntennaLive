using Dapper;

namespace AntennaLive.Data;

public sealed record IncidentNote(long Id, long RecordedUtcTicks, string Author, long? RundownId, string Text)
{
    // SQLite reports NULL columns without their declared CLR type.
    private IncidentNote() : this(0, 0, "", null, "") { }

    public DateTimeOffset RecordedUtc => new(RecordedUtcTicks, TimeSpan.Zero);
}

/// <summary>Main courante (ANI-11) : des notes qu'on ajoute, jamais modifiées ni supprimées.</summary>
public sealed class IncidentNoteRepository(StudioDatabase database)
{
    public const int MaxLength = 500;

    private const string Select = """
        SELECT id AS Id, recorded_utc_ticks AS RecordedUtcTicks, author AS Author, rundown_id AS RundownId, text AS Text
        FROM incident_note
        """;

    public Task AddAsync(DateTimeOffset at, string author, long? rundownId, string text, CancellationToken token)
    {
        text = text.Trim();
        if (text.Length is 0 or > MaxLength)
            throw new ArgumentOutOfRangeException(nameof(text));

        return database.RunAsync(connection => connection.Execute(new CommandDefinition("""
            INSERT INTO incident_note(recorded_utc_ticks, author, rundown_id, text)
            VALUES (@ticks, @author, @rundownId, @text)
            """, new { ticks = at.UtcTicks, author, rundownId, text }, cancellationToken: token)), token);
    }

    public Task<IncidentNote[]> ReadAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<IncidentNote>(new CommandDefinition(
            Select + " WHERE recorded_utc_ticks >= @From AND recorded_utc_ticks < @Until ORDER BY recorded_utc_ticks, id",
            new { From = from.UtcTicks, Until = until.UtcTicks }, cancellationToken: token)).ToArray(), token);

    /// <summary>Les dernières notes, la plus récente d'abord.</summary>
    public Task<IncidentNote[]> RecentAsync(int count, CancellationToken token) =>
        database.RunAsync(connection => connection.Query<IncidentNote>(new CommandDefinition(
            Select + " ORDER BY recorded_utc_ticks DESC, id DESC LIMIT @count",
            new { count }, cancellationToken: token)).ToArray(), token);
}

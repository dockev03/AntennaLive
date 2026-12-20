namespace AntennaLive.Core;

/// <summary>
/// Changements d'un média lus d'un CSV (MED-24). Une propriété nulle ne change rien : une cellule vide n'efface jamais
/// une valeur.
/// </summary>
public sealed record MediaCsvUpdate(long Id)
{
    public string? Title { get; init; }
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? AlbumArtist { get; init; }
    public string? Composer { get; init; }
    public long? Year { get; init; }
    public string? Genre { get; init; }
    public long? CategoryId { get; init; }
    public string? Isrc { get; init; }
    public string? Label { get; init; }
    public long? Bpm { get; init; }

    /// <summary>Étiquettes qui remplacent celles du média ; <c>null</c> les laisse.</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    public bool HasChanges => this != new MediaCsvUpdate(Id);
}

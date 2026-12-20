using System.Text.Json;
using System.Text.Json.Serialization;

namespace AntennaLive.Core;

/// <summary>
/// Réglages d'une recherche de la médiathèque (MED-25) : le texte de recherche (titre, artiste, catégorie), l'étiquette,
/// la décennie, les fichiers manquants et la plage de tempo. Une valeur absente ne filtre pas.
/// </summary>
public sealed record MediaFilterCriteria
{
    public const int MaxNameLength = 60;

    public string Search { get; init; } = "";
    public string? Tag { get; init; }
    public long? Decade { get; init; }
    public bool MissingOnly { get; init; }
    public long? BpmMin { get; init; }
    public long? BpmMax { get; init; }

    [JsonIgnore]
    public bool HasBpmRange => BpmMin is not null || BpmMax is not null;

    /// <summary>Vrai si ce tempo est dans la plage ; sans tempo connu, un titre est écarté dès qu'une borne est posée.</summary>
    public bool BpmMatches(long? bpm) =>
        !HasBpmRange || (bpm is long value && (BpmMin is not long min || value >= min) && (BpmMax is not long max || value <= max));

    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>Critères lus d'un JSON enregistré ; <c>null</c> si illisible.</summary>
    public static MediaFilterCriteria? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<MediaFilterCriteria>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Filtre sauvegardé (MED-25), rappelable d'un clic.</summary>
public sealed record MediaFilter(long Id, string Name, MediaFilterCriteria Criteria);

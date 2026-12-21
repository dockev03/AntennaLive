using System.Text.Json.Serialization;

namespace AntennaLive.Core;

/// <summary>Traitement d'une catégorie (AUD-14). Valeurs stockées dans <c>category.processing</c> : ne pas renuméroter.</summary>
public enum ProcessingProfile
{
    None = 0,
    Voice = 1,
    Music = 2,
    Advert = 3
}

/// <summary>
/// Réglage d'un profil (AUD-14) : coupe-bas, correcteur de présence, compresseur. Pas de gain de rattrapage : le
/// compresseur ne fait que baisser, la normalisation (MED-10) et la crête mesurée restent justes.
/// </summary>
/// <param name="HighPassHz">Coupe-bas du 2e ordre ; 0 = coupé.</param>
/// <param name="PresenceDb">Gain en cloche à <paramref name="PresenceHz"/> ; 0 = coupé.</param>
/// <param name="ThresholdDb">Seuil du compresseur en dBFS, crête de la paire stéréo.</param>
/// <param name="Ratio">Taux de compression ; 1 = coupé.</param>
public sealed record ProcessingParameters(double HighPassHz, double PresenceDb, double PresenceHz, double ThresholdDb,
    double Ratio, int AttackMs, int ReleaseMs)
{
    public const double MinHighPassHz = 20;
    public const double MaxHighPassHz = 200;
    public const double MaxPresenceDb = 6;
    public const double MinPresenceHz = 1000;
    public const double MaxPresenceHz = 8000;
    public const double MinThresholdDb = -40;
    public const double MaxThresholdDb = 0;
    public const double MaxRatio = 8;
    public const int MinAttackMs = 1;
    public const int MaxAttackMs = 100;
    public const int MinReleaseMs = 20;
    public const int MaxReleaseMs = 1000;

    public static ProcessingParameters DefaultVoice { get; } = new(80, 2, 3000, -20, 3, 5, 150);
    public static ProcessingParameters DefaultMusic { get; } = new(0, 0, 3000, -14, 1.5, 20, 300);
    public static ProcessingParameters DefaultAdvert { get; } = new(40, 0, 3000, -16, 2, 10, 200);

    [JsonIgnore]
    public bool IsValid =>
        double.IsFinite(HighPassHz) && (HighPassHz == 0 || HighPassHz is >= MinHighPassHz and <= MaxHighPassHz) &&
        double.IsFinite(PresenceDb) && Math.Abs(PresenceDb) <= MaxPresenceDb &&
        double.IsFinite(PresenceHz) && PresenceHz is >= MinPresenceHz and <= MaxPresenceHz &&
        double.IsFinite(ThresholdDb) && ThresholdDb is >= MinThresholdDb and <= MaxThresholdDb &&
        double.IsFinite(Ratio) && Ratio is >= 1 and <= MaxRatio &&
        AttackMs is >= MinAttackMs and <= MaxAttackMs && ReleaseMs is >= MinReleaseMs and <= MaxReleaseMs;

    /// <summary>Rien à faire : le fichier passe tel quel.</summary>
    [JsonIgnore]
    public bool IsNeutral => HighPassHz == 0 && PresenceDb == 0 && Ratio == 1;
}

/// <summary>Traitement par catégorie (AUD-14), réglage <c>audio.processing.v1</c>, modifiable en mode Admin.</summary>
public sealed record ProcessingSettings(bool Enabled, ProcessingParameters Voice, ProcessingParameters Music,
    ProcessingParameters Advert)
{
    public static ProcessingSettings Default { get; } = new(true, ProcessingParameters.DefaultVoice,
        ProcessingParameters.DefaultMusic, ProcessingParameters.DefaultAdvert);

    [JsonIgnore]
    public bool IsValid => Voice is { IsValid: true } && Music is { IsValid: true } && Advert is { IsValid: true };

    /// <summary>Paramètres à appliquer, nul si rien ne doit être fait (coupé, profil Aucun ou réglage neutre).</summary>
    public ProcessingParameters? For(ProcessingProfile profile)
    {
        if (!Enabled)
            return null;
        var parameters = profile switch
        {
            ProcessingProfile.Voice => Voice,
            ProcessingProfile.Music => Music,
            ProcessingProfile.Advert => Advert,
            _ => null
        };
        return parameters is { IsNeutral: false } ? parameters : null;
    }
}

/// <summary>Profil propre d'une catégorie : nul = hérite de sa parente (une catégorie racine sans profil : Aucun).</summary>
public readonly record struct CategoryProcessingRow(long Id, long? ParentId, ProcessingProfile? Profile);

public static class CategoryProcessing
{
    /// <summary>Profil effectif de <paramref name="categoryId"/>, en remontant les parentes. Aucun si inconnu.</summary>
    public static ProcessingProfile Resolve(IReadOnlyCollection<CategoryProcessingRow> categories, long? categoryId)
    {
        var byId = categories.ToDictionary(c => c.Id);
        // La profondeur bornée protège d'une boucle de parentes dans une base abîmée.
        for (int depth = 0; categoryId is { } id && byId.TryGetValue(id, out var row) && depth <= byId.Count; depth++)
        {
            if (row.Profile is { } profile)
                return Enum.IsDefined(profile) ? profile : ProcessingProfile.None;
            categoryId = row.ParentId;
        }
        return ProcessingProfile.None;
    }
}

/// <summary>
/// Atténuation par déclenchement de jingle (CW-13), réglage <c>cartwall.duck.v1</c>. Une case « Atténue les
/// autres » baisse les lecteurs A/B et les cartouches tant qu'elle joue.
/// </summary>
public sealed record DuckSettings(double DepthDb = DuckSettings.DefaultDepthDb)
{
    public const double DefaultDepthDb = -12;
    public const double MinDepthDb = -24;
    public const double MaxDepthDb = -3;
    public static readonly TimeSpan Attack = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan Release = TimeSpan.FromMilliseconds(600);

    public static DuckSettings Default { get; } = new();

    [JsonIgnore]
    public bool IsValid => double.IsFinite(DepthDb) && DepthDb is >= MinDepthDb and <= MaxDepthDb;

    [JsonIgnore]
    public float Gain => (float)Math.Pow(10, DepthDb / 20);
}

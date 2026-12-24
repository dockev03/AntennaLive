namespace AntennaLive.Core;

public sealed record MediaItem(long Id, string Path, string Title, string? Artist, string? Album,
    long? Year, string? Genre, long DurationTicks, long? CategoryId)
{
    public MediaValidity Validity { get; init; }
    /// <summary>Son venu du portail, nul pour un média de la médiathèque.</summary>
    public PortalSound? Portal { get; init; }
    public long? TrackNumber { get; init; }
    public long? TrackCount { get; init; }
    public long? DiscNumber { get; init; }
    public long? DiscCount { get; init; }
    public string? AlbumArtist { get; init; }
    public string? Composer { get; init; }
    /// <summary>BPM du tag du fichier (MED-29) ; le tempo affiché est <see cref="BpmValue"/>.</summary>
    public long? Bpm { get; init; }
    public long? BpmManual { get; init; }
    public long? BpmDetected { get; init; }
    public string? Isrc { get; init; }
    public string? Label { get; init; }
    public string? Comment { get; init; }
    /// <summary>Œuvre dont ce titre est une version (MED-27), nulle s'il n'est regroupé avec aucun autre.</summary>
    public long? WorkId { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Grille de temps de l'analyse à jour (AUD-17), absente sans pulsation nette.</summary>
    public BeatGrid? DetectedGrid { get; init; }

    /// <summary>Fiabilité de la grille détectée, de 0 à 1 ; un réglage à la main ne la change pas.</summary>
    public double? GridConfidence { get; init; }

    /// <summary>Grille réglée à la main dans l'éditeur, jamais écrasée par l'analyse.</summary>
    public BeatGrid? ManualGrid { get; init; }

    /// <summary>Grille utilisée : la réglée à la main, sinon la détectée.</summary>
    public BeatGrid? Grid => ManualGrid ?? DetectedGrid;

    public bool GridIsReliable => Grid is not null && BeatGrid.IsReliable(GridConfidence);

    /// <summary>Tempo à afficher (MED-20) : saisi ou détecté à la demande, sinon le tag, sinon la détection.</summary>
    public BpmChoice BpmValue => BpmChoice.Resolve(BpmManual, Bpm, BpmDetected);

    public long? Decade => Year is > 0 ? Year / 10 * 10 : null;

    public TimeSpan Duration => TimeSpan.FromTicks(DurationTicks);

    /// <summary>Marqueurs saisis à la main (MED-05).</summary>
    public PlaybackMarkers Markers { get; init; }

    /// <summary>Cues proposés par l'analyse à jour (MED-09), vides sans analyse.</summary>
    public AutoCues AutoCues { get; init; }

    /// <summary>Mesures de l'analyse à jour (MED-10), vides sans analyse.</summary>
    public MediaLoudness Loudness { get; init; }

    /// <summary>Boucle d'intro tant que le micro est ouvert (MED-09).</summary>
    public bool IntroLoop { get; init; }

    /// <summary>Marqueurs réellement lus : la saisie manuelle, complétée par les cues proposés.</summary>
    public PlaybackMarkers PlayMarkers => AutoCues.Apply(Markers, Duration);
}

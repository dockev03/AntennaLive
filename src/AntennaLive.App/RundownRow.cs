using System.Windows.Media;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>État d'une ligne du conducteur, qui décide de sa couleur (UI.md, 07c).</summary>
public enum RundownRowState { Queued, Next, OnAir, Played }

/// <summary>Ligne du conducteur : un titre, un titre absent de la médiathèque, ou une ligne spéciale (CON-13).</summary>
public sealed class RundownRow : ObservableObject, IRundownEntry
{
    private MediaRow? track;
    private readonly TimeSpan storedDuration;
    private string estimate = "";
    private bool isPlayed;
    private RundownRowState state;
    private double progress;
    private RundownTransition transition;
    private DateTimeOffset? startedAt;
    private bool isConcealed;
    private FixedTime? fixedTime;
    private string? sourcePath;
    private RundownPriority priority;

    public RundownRow(MediaRow track) : this(Guid.NewGuid(), track) { }

    private RundownRow(Guid id, MediaRow track, OnAirDeskOrigin? origin = null)
    {
        Id = id;
        this.track = track;
        Display = new(track.Track.Title, track.Track.Artist, track.Category.Value?.Color)
        {
            MediaId = track.Track.Id,
            RundownItemId = Id,
            OnAirDesk = origin
        };
        CategoryBrush = ThemeApplier.FromHex(track.Category.Value?.Color, ThemeApplier.Accent());
    }

    /// <summary>
    /// Son d'un écran publicitaire (POR-04) : verrouillé, sans fondu vers le son suivant, absent de la médiathèque.
    /// <paramref name="media"/> est nul si sa copie n'est pas utilisable : la ligne reste visible et sera sautée.
    /// </summary>
    internal static RundownRow ForAdBreak(Guid id, AdBreakOrigin origin, MediaItem? media, string title, string? artist,
        TimeSpan duration, bool last) => new(id, RundownItemKind.Track, title, artist, duration, adBreak: origin)
        {
            track = media is null ? null : new(media, new(null, "", "")),
            transition = last ? RundownTransition.Auto : RundownTransition.Cut,
            priority = RundownPriority.Required
        };

    private RundownRow(Guid id, RundownItemKind kind, string title, string? artist, TimeSpan duration,
        OnAirDeskOrigin? origin = null, AdBreakOrigin? adBreak = null)
    {
        Id = id;
        Kind = kind;
        AdBreak = adBreak;
        Display = new(title, artist)
        {
            OnAirDesk = origin,
            RundownItemId = kind == RundownItemKind.Track ? id : null,
            FixedSpeed = adBreak is not null,
            AdBreak = adBreak
        };
        storedDuration = duration;
        CategoryBrush = Brushes.Transparent; // Le XAML donne sa couleur au liseré d'une ligne spéciale.
    }

    /// <summary>Ligne spéciale ; la durée n'est gardée que pour une prise de parole.</summary>
    public static RundownRow Special(RundownItemKind kind, string text, TimeSpan duration = default) =>
        kind == RundownItemKind.Track
            ? throw new ArgumentException("A track needs its media.", nameof(kind))
            : new(Guid.NewGuid(), kind, text, null, kind == RundownItemKind.Microphone ? duration : TimeSpan.Zero);

    /// <summary>Ligne relue en base. <paramref name="media"/> est nul si le titre n'est plus dans la médiathèque.</summary>
    internal static RundownRow Restore(RundownItem item, MediaRow? media)
    {
        if (item.AdBreak is { } adBreak)
        {
            // La copie est contrôlée à chaque démarrage : la ligne la retrouve au premier passage de RefreshAdBreaks.
            var sound = ForAdBreak(item.Id, adBreak, null, item.Title, item.Artist, item.Duration, last: false);
            sound.transition = item.Transition;
            sound.startedAt = item.StartedAt;
            sound.fixedTime = item.Fixed;
            sound.isPlayed = item.StartedAt is not null;
            return sound;
        }
        var row = item.Kind == RundownItemKind.Track && media is not null
            ? new RundownRow(item.Id, media, item.OnAirDesk)
            : new RundownRow(item.Id, item.Kind, item.Title, item.Artist, item.Duration, item.OnAirDesk);
        row.transition = item.Transition;
        row.startedAt = item.StartedAt;
        row.fixedTime = item.Fixed;
        row.sourcePath = item.SourcePath;
        row.priority = item.Priority;
        row.isPlayed = item.StartedAt is not null;
        row.PortalLine = item.PortalLine;
        return row;
    }

    internal RundownItem ToItem() => new(Id, Kind, Display.MediaId, Display.Title, Display.Artist, Duration, Transition,
        StartedAt, Fixed, sourcePath, Priority, Display.OnAirDesk, AdBreak, PortalLine);

    /// <summary>Identifiant enregistré, stable tant que la ligne existe.</summary>
    public Guid Id { get; }
    public RundownItemKind Kind { get; }
    /// <summary>Son du plan du portail que joue cette ligne (POR-04), nul pour une ligne ordinaire.</summary>
    public AdBreakOrigin? AdBreak { get; }
    /// <summary>Ligne du conducteur du portail d'où elle vient (POR-11), nulle pour une ligne du studio.</summary>
    internal PortalLineRef? PortalLine { get; set; }
    /// <summary>Pourquoi l'écran de cette ligne ne partira pas (POR-16, POR-17), vide s'il le peut.</summary>
    public string AdBreakNotice
    {
        get;
        internal set
        {
            if (!SetProperty(ref field, value))
                return;
            OnPropertyChanged(nameof(IsAdBreakRefused));
            OnPropertyChanged(nameof(Badge));
        }
    } = "";
    public bool IsAdBreakRefused => AdBreakNotice.Length > 0;
    public bool IsAdBreak => AdBreak is not null;
    Guid? IRundownEntry.Block => AdBreak?.ItemId;
    public bool IsTrack => Kind == RundownItemKind.Track;
    /// <summary>Titre dont le média n'est plus dans la médiathèque : visible, mais il ne peut pas être lancé.</summary>
    public bool IsMissing => IsTrack && track is null;
    public bool IsPlayable => track is not null;
    public MediaItem Media => track?.Track ?? throw new InvalidOperationException("This row has no media.");
    public PlaybackDisplay Display { get; }
    /// <summary>Liseré de catégorie ; la couleur vient de la médiathèque, l'accent du thème sert de repli.</summary>
    public Brush CategoryBrush { get; internal set; }
    public bool IsOutsideValidity { get; internal set => SetProperty(ref field, value); }
    public RundownRowState State { get => state; internal set => SetProperty(ref state, value); }
    /// <summary>Avancement de la lecture (0 à 1), significatif sur la ligne en cours seulement.</summary>
    public double Progress { get => progress; internal set => SetProperty(ref progress, value); }
    public string Title => string.IsNullOrWhiteSpace(Display.Artist) ? Display.Title :
        string.Format(Strings.RundownTitleArtist, Display.Title, Display.Artist);
    /// <summary>Étiquette devant le titre : type de la ligne spéciale, ou titre absent. Vide pour un titre ordinaire.</summary>
    public string Badge => Kind switch
    {
        RundownItemKind.Stop => RundownText.BadgeStop,
        RundownItemKind.Microphone => RundownText.BadgeMicrophone,
        RundownItemKind.Note => RundownText.BadgeNote,
        RundownItemKind.Comment => RundownText.BadgeComment,
        // La raison d'abord, sur le premier son : l'écran entier ne part pas.
        _ => IsAdBreakRefused && !IsPlayed && HasFixed
            ? string.Format(RundownText.BadgeRefused, FormatFixed(Fixed!.Value.Time), AdBreakNotice) :
            IsSkipped ? RundownText.BadgeSkipped : IsMissing ? RundownText.BadgeMissing :
            // Chronique en heure stricte : signalée, jamais calée toute seule (POR-09).
            Fixed is null && track?.Track.Portal is { Strict: true, DueAt: { } due }
                ? string.Format(RundownText.BadgeStrict, due.ToLocalTime()) :
            IsAdBreak && Fixed is null ? RundownText.BadgeAdBreak : Fixed is { } wanted ? string.Format(wanted.Mode == FixedTimeMode.Hard ? RundownText.BadgeHard : RundownText.BadgeSoft,
                FormatFixed(wanted.Time)) : ""
    };
    /// <summary>Heure à laquelle la ligne est calée (CON-14).</summary>
    public FixedTime? Fixed
    {
        get => fixedTime;
        set
        {
            if (!SetProperty(ref fixedTime, value))
                return;
            OnPropertyChanged(nameof(HasFixed));
            OnPropertyChanged(nameof(Badge));
        }
    }
    public RundownPriority Priority
    {
        get => priority;
        internal set
        {
            if (SetProperty(ref priority, value))
                OnPropertyChanged(nameof(PriorityLabel));
        }
    }

    public string PriorityLabel => Priority switch
    {
        RundownPriority.Required => RundownText.Required,
        RundownPriority.CutCandidate => RundownText.CutCandidate,
        _ => ""
    };

    public bool HasFixed => Fixed is not null;
    /// <summary>Ligne sautée par une heure fixe : derrière la lecture sans être jamais partie. État déduit, non enregistré.</summary>
    public bool IsSkipped => IsTrack && IsPlayed && StartedAt is null;
    public string Estimate { get => estimate; set => SetProperty(ref estimate, value); }
    public bool IsPlayed
    {
        get => isPlayed;
        internal set
        {
            if (SetProperty(ref isPlayed, value))
                OnPropertyChanged(nameof(Badge));
        }
    }
    /// <summary>Commentaire de préparation masqué par l'animateur : la ligne reste dans le conducteur.</summary>
    public bool IsConcealed { get => isConcealed; internal set => SetProperty(ref isConcealed, value); }
    public RundownTransition Transition { get => transition; set => SetProperty(ref transition, value); }
    public RundownAudio? Audio { get; set; }
    public DateTimeOffset? StartedAt { get => startedAt; set => SetProperty(ref startedAt, value); }
    internal bool HasStarted => StartedAt is not null || Audio?.Started == true;
    public bool Failed { get => field || IsMissing; private set; }

    internal void Relink(MediaItem replacement)
    {
        if (track is not { } row || row.Track.Id != replacement.Id)
            return;
        track = row with { Track = replacement };
        if (!HasStarted && !IsPlayed)
            Retry();
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(IntroText));
        OnPropertyChanged(nameof(Badge));
    }

    /// <summary>Nouvelle occurrence à jouer, à son rang : l'heure fixe reste sur la ligne d'origine.</summary>
    internal RundownRow CopyForReplay() => track is not null
        ? new(Guid.NewGuid(), track, Display.OnAirDesk) { Transition = Transition }
        : new(Guid.NewGuid(), Kind, Display.Title, Display.Artist, storedDuration, Display.OnAirDesk)
        { Transition = Transition, sourcePath = sourcePath };

    /// <summary>Nouvelle version d'une ligne spéciale modifiée, au même identifiant.</summary>
    internal RundownRow WithText(string text, TimeSpan duration) => new(Id, Kind, text, null,
        Kind == RundownItemKind.Microphone ? duration : TimeSpan.Zero, Display.OnAirDesk)
    { priority = priority };

    private (TimeSpan Start, TimeSpan End) Range => RundownTiming.PlaybackRange(Media.Duration, Media.PlayMarkers);
    public TimeSpan Duration => Audio?.Duration ?? (track is null ? storedDuration : Range.End - Range.Start);
    public TimeSpan? Segue => Audio is { } audio ? audio.Segue :
        track is null ? null : RundownTiming.SegueOffset(Media.PlayMarkers, Range.Start, Range.End);
    TimeSpan? IRundownEntry.Crossfade => Audio?.Crossfade;
    public string DurationText => IsTrack || Kind == RundownItemKind.Microphone ? FormatDuration(Duration) : "";
    internal TimeSpan? Intro => track is not null && Media.PlayMarkers.IntroEnd is { } intro && intro > Range.Start && intro < Range.End
        ? intro - Range.Start : null;
    /// <summary>Durée entre le début de l'outro et la fin de lecture, si le repère existe.</summary>
    internal TimeSpan? Outro => track is not null && Media.PlayMarkers.OutroStart is { } outro && outro > Range.Start && outro < Range.End
        ? Range.End - outro : null;
    public string IntroText => Intro is { } intro ? FormatDuration(intro) : "";

    internal static string FormatFixed(TimeOnly time) =>
        time.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    internal static string FormatDuration(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    public void MarkFailed()
    {
        Audio?.Cancel();
        Audio = null;
        Failed = true;
    }

    public void Retry() => Failed = false;

    public static IReadOnlyList<TransitionChoice> Choices { get; } =
    [
        new(RundownTransition.Auto, Strings.RundownAuto), new(RundownTransition.Stop, Strings.Stop),
        new(RundownTransition.Fade, Strings.RundownFade), new(RundownTransition.Cut, Strings.RundownCut)
    ];

    public sealed record TransitionChoice(RundownTransition Value, string Label);
}

using AntennaLive.Audio;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public sealed class CartridgeSlotViewModel(int number) : ObservableObject
{
    public const string DefaultColor = "#AFBED2";

    public int Number { get; } = number;
    public PlayerId Player => PlayerId.Cartridge1 + Number - 1;
    public CartridgeSlot? Slot { get; private set; }

    /// <summary>Instance transmise au lecteur : sert à reconnaître cette cartouche dans l'instantané.</summary>
    public PlaybackDisplay? Display { get; private set; }

    public CartridgeState State { get; private set; }

    /// <summary>Le chargement a réussi : le lecteur porte ce fichier (même s'il n'est pas encore rendu).</summary>
    internal bool Loaded { get; set; }
    internal CartridgeSlot? PendingRelink { get; set; }
    internal bool Failed { get; set; }
    internal bool Loading { get; set; }
    internal bool Rewinding { get; set; }
    internal bool NeedsLoad => Slot is not null && !Loaded && !Failed && !Loading;

    public string Title { get; private set => SetProperty(ref field, value); } = "";
    public string Artist { get; private set => SetProperty(ref field, value); } = "";
    public string Color { get; private set => SetProperty(ref field, value); } = DefaultColor;
    public string Output { get; internal set => SetProperty(ref field, value); } = "";

    /// <summary>Tranche X32 et position de son fader (CAR-04), vide sans console ou sans tranche.</summary>
    public string Fader { get; private set => SetProperty(ref field, value); } = "";

    /// <summary>En lecture avec le fader baissé : la cartouche est inaudible.</summary>
    public bool IsFaderWarning { get; private set => SetProperty(ref field, value); }

    internal void ShowFader(FaderLabel label)
    {
        Fader = label.Text;
        IsFaderWarning = label.IsLow && IsOnAir;
    }

    /// <summary>Niveau de la cartouche (AUD-08).</summary>
    public MeterReading Level { get; private set => SetProperty(ref field, value); }

    private MeterBallistics? ballistics;

    internal void UpdateLevel(LevelMeter meter, TimeProvider time) =>
        Level = (ballistics ??= new MeterBallistics(meter, time)).Update();

    public string TimeText { get; private set => SetProperty(ref field, value); } = "";
    public string StateText { get; private set => SetProperty(ref field, value); } = CartridgeText.Empty;
    public string PlayLabel { get; private set => SetProperty(ref field, value); } = CartridgeText.Play;
    public bool IsEmpty { get; private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(HasSound)); } } = true;
    public bool HasSound => !IsEmpty;
    public bool IsOutsideValidity { get; internal set => SetProperty(ref field, value); }
    public bool IsOnAir { get; private set => SetProperty(ref field, value); }
    public bool IsPaused { get; private set => SetProperty(ref field, value); }
    public bool IsEnding { get; private set => SetProperty(ref field, value); }
    public double Progress { get; private set => SetProperty(ref field, value); }
    public string PlayGlyph { get; private set => SetProperty(ref field, value); } = "▶";
    public bool IsReady { get; private set => SetProperty(ref field, value); }

    /// <summary>Alerte de fin (CAR-05) : orange ou rouge, jamais les deux (le rouge est prioritaire).</summary>
    public bool IsOrangeAlert { get; private set => SetProperty(ref field, value); }
    public bool IsRedAlert { get; private set => SetProperty(ref field, value); }

    /// <summary>Le rouge clignote (bandeau seulement) si le réglage l'autorise.</summary>
    public bool IsBlinking { get; private set => SetProperty(ref field, value); }

    /// <summary>Nom accessible du bouton Lecture, lancement de secours (CAR-06).</summary>
    public string PlayName => string.Format(CartridgeText.RescueName, Number);

    internal CartridgeAlertSettings Alerts { get; set; } = CartridgeAlertSettings.Default;

    /// <summary>Vrai pendant qu'un titre de la médiathèque survole la cartouche (glisser-déposer).</summary>
    public bool IsDropTarget { get; internal set => SetProperty(ref field, value); }

    public void Assign(CartridgeSlot? slot)
    {
        Slot = slot;
        PendingRelink = null;
        Display = slot is null ? null : new PlaybackDisplay(slot.Title, slot.Artist, slot.CategoryColor) { MediaId = slot.MediaId };
        Loaded = Failed = Loading = Rewinding = false;
        ShowTags(slot?.Title ?? "", slot?.Artist);
        Color = slot?.CategoryColor ?? DefaultColor;
        IsEmpty = slot is null;
        Apply(CartridgeState.Resolve(slot is not null, Display, default, slot?.Duration ?? TimeSpan.Zero));
    }

    internal void ShowTags(string title, string? artist)
    {
        Title = title;
        Artist = artist ?? "";
    }

    internal void PrepareDisplay()
    {
        if (Slot is { } slot && (Display?.Title != Title || (Display?.Artist ?? "") != Artist))
            Display = new PlaybackDisplay(Title, Artist == "" ? null : Artist, slot.CategoryColor) { MediaId = slot.MediaId };
    }

    public void Apply(CartridgeState state)
    {
        State = state;
        IsOnAir = state.IsOnAir;
        IsPaused = state.Phase == CartridgePhase.Paused;
        IsEnding = state.Phase == CartridgePhase.Ending;
        Progress = state.Progress;
        IsReady = state.Phase == CartridgePhase.Ready;
        PlayLabel = state.IsOnAir ? CartridgeText.Pause : CartridgeText.Play;
        PlayGlyph = state.IsOnAir ? "⏸" : "▶";
        TimeText = state.Phase == CartridgePhase.Empty ? "" : CartridgeState.Format(state.Remaining);

        var level = CartridgeAlert.Level(state, Slot?.Duration ?? TimeSpan.Zero, Alerts.Thresholds);
        IsRedAlert = level == RundownAlertLevel.Red;
        IsOrangeAlert = level == RundownAlertLevel.Orange;
        IsBlinking = IsRedAlert && Alerts.Blink;
        StateText = level != RundownAlertLevel.None
            ? string.Format(CartridgeText.EndsIn, CartridgeAlert.FormatWhole(state.Remaining))
            : state.Phase switch
            {
                CartridgePhase.Empty => CartridgeText.Empty,
                CartridgePhase.Unavailable => CartridgeText.Unavailable,
                CartridgePhase.Ready => CartridgeText.Ready,
                CartridgePhase.Paused => CartridgeText.Paused,
                _ => CartridgeText.OnAir
            };
    }
}

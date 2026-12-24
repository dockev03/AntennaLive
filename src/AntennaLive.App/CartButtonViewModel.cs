using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public sealed class CartButtonViewModel(int number, int row, int column) : ObservableObject
{
    public bool IsOutsideValidity { get; internal set => SetProperty(ref field, value); }

    public const string DefaultColor = "#AFBED2";

    public int Number { get; } = number;
    public int Row { get; } = row;
    public int Column { get; } = column;
    public CartSlot? Slot { get; private set; }

    /// <summary>Titre affecté, pour la pochette et le BPM du coin (MED-21, MED-20).</summary>
    public long? MediaId => Slot?.MediaId;

    /// <summary>Instance transmise au lecteur : sert à reconnaître ce bouton dans l'instantané.</summary>
    public PlaybackDisplay? Display { get; private set; }

    public string Artist { get; private set => SetProperty(ref field, value); } = "";
    public string Title { get; private set => SetProperty(ref field, value); } = "";
    public string Color { get; private set => SetProperty(ref field, value); } = DefaultColor;
    public string TimeText { get; private set => SetProperty(ref field, value); } = "";
    public string StateText { get; private set => SetProperty(ref field, value); } = CartWallText.EmptyHint;
    public bool IsEmpty
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasSound));
                OnPropertyChanged(nameof(CanEdit));
            }
        }
    } = true;
    public bool HasSound => !IsEmpty;
    public bool IsPlaying { get; private set => SetProperty(ref field, value); }
    public bool IsEnding { get; private set => SetProperty(ref field, value); }
    public double Progress { get; private set => SetProperty(ref field, value); }

    /// <summary>Vrai pendant qu'un titre de la médiathèque survole la case (glisser-déposer).</summary>
    public bool IsDropTarget { get; internal set => SetProperty(ref field, value); }

    public CartButtonMode Mode => Slot?.Mode ?? CartButtonMode.OneShot;
    public bool IsLoop => Mode == CartButtonMode.Loop;
    public bool IsOneShotMode => Mode == CartButtonMode.OneShot;
    public bool IsToggleMode => Mode == CartButtonMode.Toggle;
    public bool IsRestartMode => Mode == CartButtonMode.Restart;

    public CartLane Lane => Slot?.Lane ?? CartLane.A;
    public int ExclusiveGroup => Slot?.ExclusiveGroup ?? CartExclusiveGroup.None;
    public double GainDb => Slot?.GainDb ?? CartButtonGain.Default;

    /// <summary>La case baisse les lecteurs A/B et les cartouches tant qu'elle joue (CW-13).</summary>
    public bool Ducks => Slot?.Ducks == true;

    /// <summary>Couleur choisie pour la case (CW-11), <c>null</c> = couleur de la catégorie.</summary>
    public string? ChosenColor => Slot?.Color;

    /// <summary>Verrou des pages (CW-10), posé par le vue-modèle du cart wall : les réglages de la case sont alors grisés.</summary>
    public bool IsLocked { get; internal set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(CanEdit)); } }

    /// <summary>Vrai si la case est affectée et que les pages ne sont pas verrouillées.</summary>
    public bool CanEdit => HasSound && !IsLocked;

    /// <summary>Voie, groupe et gain affichés sur la case : « B », « B · G2 », « B · G2 · +3 dB », vide pour une case vide.</summary>
    public string Badge
    {
        get
        {
            if (Slot is null)
                return "";
            string text = ExclusiveGroup == CartExclusiveGroup.None
                ? Lane.ToString()
                : string.Format(CartWallText.LaneAndGroupBadge, Lane, ExclusiveGroup);
            text = GainDb == 0 ? text : string.Format(CartWallText.GainBadge, text, GainDb);
            return Ducks ? string.Format(CartWallText.DuckBadge, text) : text;
        }
    }

    public void Assign(CartSlot? slot)
    {
        Slot = slot;
        OnPropertyChanged(nameof(MediaId));
        Display = slot is null ? null : NewDisplay(slot, slot.Title, slot.Artist);
        ShowTags(slot?.Title ?? "", slot?.Artist);
        Color = slot?.Color ?? slot?.CategoryColor ?? DefaultColor;
        IsEmpty = slot is null;
        RaiseLaneChanged();
        RaiseModeChanged();
        Apply(CartButtonState.Resolve(slot is not null, Display, default, IsLoop));
    }

    /// <summary>Met à jour le mode sans changer l'instance de <see cref="Display"/> : un son en cours reste reconnu.</summary>
    public void SetMode(CartButtonMode mode)
    {
        if (Slot is null)
            return;
        Slot = Slot with { Mode = mode };
        RaiseModeChanged();
    }

    /// <summary>Change la voie (CW-07). Le vue-modèle refuse ce changement pendant la lecture de la case.</summary>
    public void SetLane(CartLane lane)
    {
        if (Slot is null)
            return;
        Slot = Slot with { Lane = lane };
        RaiseLaneChanged();
    }

    /// <summary>
    /// Change le groupe exclusif (CW-12). Le groupe voyage avec le son (<see cref="PlaybackDisplay.ExclusiveGroup"/>) :
    /// une nouvelle instance est créée, ce que le vue-modèle n'autorise que case arrêtée.
    /// </summary>
    public void SetExclusiveGroup(int group)
    {
        if (Slot is not { } slot)
            return;
        Slot = slot with { ExclusiveGroup = group };
        Display = NewDisplay(Slot, Title, Artist == "" ? null : Artist);
        RaiseLaneChanged();
    }

    /// <summary>Change le gain de la case (CW-11). Le vue-modèle le refuse pendant la lecture : le gain est fixé à l'ouverture.</summary>
    public void SetGain(double gainDb)
    {
        if (Slot is null)
            return;
        Slot = Slot with { GainDb = gainDb };
        RaiseLaneChanged();
    }

    /// <summary>Atténuation (CW-13). Le vue-modèle la refuse pendant la lecture : elle est fixée à l'ouverture.</summary>
    public void SetDucks(bool ducks)
    {
        if (Slot is null)
            return;
        Slot = Slot with { Ducks = ducks };
        RaiseLaneChanged();
    }

    /// <summary>Change la couleur de la case (CW-11) ; <c>null</c> reprend celle de la catégorie.</summary>
    public void SetColor(string? color)
    {
        if (Slot is not { } slot)
            return;
        Slot = slot with { Color = color };
        Color = color ?? slot.CategoryColor ?? DefaultColor;
        OnPropertyChanged(nameof(ChosenColor));
    }

    internal void Relink(MediaItem track)
    {
        if (Slot is { } slot && slot.MediaId == track.Id)
        {
            Slot = slot with { Path = track.Path, Duration = track.Duration, Loudness = track.Loudness };
            if (track.Portal is not null) // La chronique suit le plan, son titre compris.
                ShowTags(track.Title, track.Artist);
        }
    }

    internal void ShowTags(string title, string? artist)
    {
        Title = title;
        Artist = artist ?? "";
    }

    internal void PrepareDisplay()
    {
        if (Slot is { } slot && (Display?.Title != Title || (Display?.Artist ?? "") != Artist))
            Display = NewDisplay(slot, Title, Artist == "" ? null : Artist);
    }

    public void Apply(CartButtonState state)
    {
        IsPlaying = state.IsPlaying;
        IsEnding = state.Phase == CartButtonPhase.Ending;
        Progress = state.Progress;
        (TimeText, StateText) = state.Phase switch
        {
            CartButtonPhase.Playing or CartButtonPhase.Ending => (CartridgeState.Format(state.Remaining), CartWallText.Playing),
            CartButtonPhase.Ready when Slot is { } slot => (Format(slot.Duration), CartWallText.Ready),
            _ => ("", CartWallText.EmptyHint)
        };
    }

    private static PlaybackDisplay NewDisplay(CartSlot slot, string title, string? artist) =>
        new(title, artist, slot.CategoryColor) { MediaId = slot.MediaId, ExclusiveGroup = slot.ExclusiveGroup };

    private void RaiseLaneChanged()
    {
        OnPropertyChanged(nameof(Lane));
        OnPropertyChanged(nameof(ExclusiveGroup));
        OnPropertyChanged(nameof(GainDb));
        OnPropertyChanged(nameof(Ducks));
        OnPropertyChanged(nameof(ChosenColor));
        OnPropertyChanged(nameof(Badge));
    }

    private void RaiseModeChanged()
    {
        OnPropertyChanged(nameof(Mode));
        OnPropertyChanged(nameof(IsLoop));
        OnPropertyChanged(nameof(IsOneShotMode));
        OnPropertyChanged(nameof(IsToggleMode));
        OnPropertyChanged(nameof(IsRestartMode));
    }

    private static string Format(TimeSpan time)
    {
        var rounded = TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds));
        return $"{(int)rounded.TotalMinutes}:{rounded.Seconds:D2}";
    }
}

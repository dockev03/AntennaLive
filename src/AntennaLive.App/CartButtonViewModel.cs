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

    /// <summary>Instance transmise au lecteur : sert à reconnaître ce bouton dans l'instantané.</summary>
    public PlaybackDisplay? Display { get; private set; }

    public string Artist { get; private set => SetProperty(ref field, value); } = "";
    public string Title { get; private set => SetProperty(ref field, value); } = "";
    public string Color { get; private set => SetProperty(ref field, value); } = DefaultColor;
    public string TimeText { get; private set => SetProperty(ref field, value); } = "";
    public string StateText { get; private set => SetProperty(ref field, value); } = CartWallText.EmptyHint;
    public bool IsEmpty { get; private set { if (SetProperty(ref field, value)) OnPropertyChanged(nameof(HasSound)); } } = true;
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

    public void Assign(CartSlot? slot)
    {
        Slot = slot;
        Display = slot is null ? null : new PlaybackDisplay(slot.Title, slot.Artist, slot.CategoryColor) { MediaId = slot.MediaId };
        ShowTags(slot?.Title ?? "", slot?.Artist);
        Color = slot?.CategoryColor ?? DefaultColor;
        IsEmpty = slot is null;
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

    internal void Relink(MediaItem track)
    {
        if (Slot is { } slot && slot.MediaId == track.Id)
            Slot = slot with { Path = track.Path, Duration = track.Duration, Loudness = track.Loudness };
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

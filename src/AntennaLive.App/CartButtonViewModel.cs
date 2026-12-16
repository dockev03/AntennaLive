using AntennaLive.Audio;
using AntennaLive.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

public sealed class CartButtonViewModel(int number, int row, int column) : ObservableObject
{
    public const string DefaultColor = "#AFBED2";

    public int Number { get; } = number;
    public int Row { get; } = row;
    public int Column { get; } = column;
    public CartSlot? Slot { get; private set; }

    /// <summary>Instance transmise au lecteur : sert à reconnaître ce bouton dans l'instantané.</summary>
    public PlaybackDisplay? Display { get; private set; }

    public string Title { get; private set => SetProperty(ref field, value); } = "";
    public string Color { get; private set => SetProperty(ref field, value); } = DefaultColor;
    public string TimeText { get; private set => SetProperty(ref field, value); } = "";
    public string StateText { get; private set => SetProperty(ref field, value); } = CartWallText.EmptyHint;
    public bool IsEmpty { get; private set => SetProperty(ref field, value); } = true;
    public bool IsPlaying { get; private set => SetProperty(ref field, value); }
    public bool IsEnding { get; private set => SetProperty(ref field, value); }
    public double Progress { get; private set => SetProperty(ref field, value); }
    public bool IsSelected { get; internal set => SetProperty(ref field, value); }

    public void Assign(CartSlot? slot)
    {
        Slot = slot;
        Display = slot is null ? null : new PlaybackDisplay(slot.Title, slot.Artist, slot.CategoryColor);
        Title = slot?.Title ?? "";
        Color = slot?.CategoryColor ?? DefaultColor;
        IsEmpty = slot is null;
        Apply(CartButtonState.Resolve(slot is not null, Display, default));
    }

    public void Apply(CartButtonState state)
    {
        IsPlaying = state.IsPlaying;
        IsEnding = state.Phase == CartButtonPhase.Ending;
        Progress = state.Progress;
        (TimeText, StateText) = state.Phase switch
        {
            CartButtonPhase.Playing or CartButtonPhase.Ending => (Format(state.Remaining), CartWallText.Playing),
            CartButtonPhase.Ready when Slot is { } slot => (Format(slot.Duration), CartWallText.Ready),
            _ => ("", CartWallText.EmptyHint)
        };
    }

    private static string Format(TimeSpan time)
    {
        var rounded = TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds));
        return $"{(int)rounded.TotalMinutes}:{rounded.Seconds:D2}";
    }
}

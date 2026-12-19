using AntennaLive.Audio;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartWallLogicTests
{
    [Fact]
    public void DefaultGridIsSixByFourAndNumbersFollowReadingOrder()
    {
        var grid = CartGridLayout.Default;
        Assert.Equal(6, grid.Columns);
        Assert.Equal(4, grid.Rows);
        Assert.Equal(24, grid.CellCount);
        Assert.Equal(1, grid.Number(0, 0));
        Assert.Equal(6, grid.Number(0, 5));
        Assert.Equal(7, grid.Number(1, 0));
        Assert.Equal(24, grid.Number(3, 5));
    }

    [Theory]
    [InlineData(0, 1f)]
    [InlineData(6, 1.9952623f)]
    [InlineData(-6, 0.5011872f)]
    [InlineData(-24, 0.0630957f)]
    public void CellGainConvertsDecibelsToALinearFactor(double gainDb, float expected) =>
        Assert.Equal(expected, CartButtonGain.Linear(gainDb), 5);

    [Theory]
    [InlineData(-24, true)]
    [InlineData(0, true)]
    [InlineData(6, true)]
    [InlineData(6.01, false)]
    [InlineData(-24.01, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void CellGainStaysBetweenMinusTwentyFourAndPlusSixDecibels(double gainDb, bool valid) =>
        Assert.Equal(valid, CartButtonGain.IsValid(gainDb));

    [Fact]
    public void EveryGainPresetIsValidAndZeroIsOffered() =>
        Assert.True(CartButtonGain.Presets.All(CartButtonGain.IsValid) && CartButtonGain.Presets.Contains(0));

    [Fact]
    public void ThePaletteAcceptsItsOwnColorsInAnyCaseAndNullButNothingElse()
    {
        Assert.All(CartPalette.All, color => Assert.True(CartPalette.IsValid(color.Hex.ToLowerInvariant())));
        Assert.Equal(CartPalette.All.Count, CartPalette.All.Select(color => color.Hex).Distinct().Count());
        Assert.True(CartPalette.IsValid(null));
        Assert.False(CartPalette.IsValid("#000000"));
        Assert.False(CartPalette.IsValid(""));
        Assert.Null(CartPalette.Normalize(null));
        Assert.Equal("#4C9AFF", CartPalette.Normalize("#4c9aff"));
        Assert.Throws<ArgumentOutOfRangeException>(() => CartPalette.Normalize("red"));
    }

    [Fact]
    public void EveryPaletteColorHasALabel() =>
        Assert.All(CartPalette.All, color => Assert.False(string.IsNullOrWhiteSpace(CartWallText.ColorName(color.Name))));

    [Fact]
    public void GridContainsOnlyItsOwnCells()
    {
        var grid = new CartGridLayout(3, 2);
        Assert.True(grid.Contains(1, 2));
        Assert.False(grid.Contains(2, 0));
        Assert.False(grid.Contains(0, 3));
        Assert.False(grid.Contains(-1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Number(2, 0));
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(9, 4)]
    [InlineData(6, 0)]
    [InlineData(6, 9)]
    public void GridRejectsSizesOutsideOneToEight(int columns, int rows) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new CartGridLayout(columns, rows));

    private static PlayerSnapshot Snapshot(PlayerState state, double seconds, double duration, PlaybackDisplay? display) =>
        new(state, (long)(seconds * Player.SampleRate), TimeSpan.FromSeconds(duration), 0, false) { Display = display };

    [Fact]
    public void UnassignedButtonIsEmptyWhateverTheLaneDoes()
    {
        var display = new PlaybackDisplay("Jingle");
        var state = CartButtonState.Resolve(false, null, Snapshot(PlayerState.Playing, 1, 10, display));
        Assert.Equal(CartButtonPhase.Empty, state.Phase);
        Assert.False(state.IsPlaying);
    }

    [Fact]
    public void PlayingButtonShowsRemainingTimeAndProgress()
    {
        var display = new PlaybackDisplay("Jingle");
        var state = CartButtonState.Resolve(true, display, Snapshot(PlayerState.Playing, 5, 20, display));
        Assert.Equal(CartButtonPhase.Playing, state.Phase);
        Assert.True(state.IsPlaying);
        Assert.Equal(TimeSpan.FromSeconds(15), state.Remaining);
        Assert.Equal(0.25, state.Progress, 3);
    }

    [Fact]
    public void EndingPhaseStaysActive()
    {
        var display = new PlaybackDisplay("Bed");
        var state = CartButtonState.Resolve(true, display, Snapshot(PlayerState.Ending, 19, 20, display));
        Assert.Equal(CartButtonPhase.Ending, state.Phase);
        Assert.True(state.IsPlaying);
    }

    [Fact]
    public void OnlyTheButtonWhoseDisplayIsPlayingTurnsRed()
    {
        var first = new PlaybackDisplay("Même titre");
        var second = new PlaybackDisplay("Même titre");
        var snapshot = Snapshot(PlayerState.Playing, 1, 10, first);
        Assert.True(CartButtonState.Resolve(true, first, snapshot).IsPlaying);
        Assert.Equal(CartButtonPhase.Ready, CartButtonState.Resolve(true, second, snapshot).Phase);
    }

    [Theory]
    [InlineData(PlayerState.Empty)]
    [InlineData(PlayerState.Loaded)]
    [InlineData(PlayerState.Paused)]
    [InlineData(PlayerState.Played)]
    public void InactiveLaneLeavesTheButtonReady(PlayerState laneState)
    {
        var display = new PlaybackDisplay("Jingle");
        var state = CartButtonState.Resolve(true, display, Snapshot(laneState, 2, 10, display));
        Assert.Equal(CartButtonPhase.Ready, state.Phase);
        Assert.Equal(0, state.Progress);
    }

    [Fact]
    public void ProgressIsClampedAndSafeWithoutDuration()
    {
        var display = new PlaybackDisplay("Jingle");
        Assert.Equal(1, CartButtonState.Resolve(true, display, Snapshot(PlayerState.Playing, 12, 10, display)).Progress);
        Assert.Equal(0, CartButtonState.Resolve(true, display, Snapshot(PlayerState.Playing, 1, 0, display)).Progress);
    }

    [Fact]
    public void ButtonViewModelFormatsReadyDurationThenRemainingTime()
    {
        var slot = new AntennaLive.Data.CartSlot(0, 1, 7, "jingle.wav", "Jingle", "Radio", TimeSpan.FromSeconds(75), "#FFB86A");
        var button = new CartButtonViewModel(2, 0, 1);
        Assert.True(button.IsEmpty);
        Assert.Equal(CartWallText.EmptyHint, button.StateText);

        button.Assign(slot);
        Assert.False(button.IsEmpty);
        Assert.Equal("#FFB86A", button.Color);
        Assert.Equal("1:15", button.TimeText);
        Assert.Equal(CartWallText.Ready, button.StateText);

        button.Apply(CartButtonState.Resolve(true, button.Display, Snapshot(PlayerState.Playing, 10.2, 75, button.Display)));
        Assert.True(button.IsPlaying);
        Assert.Equal("1:04.8", button.TimeText);
        Assert.Equal(CartWallText.Playing, button.StateText);
    }

    [Fact]
    public void ALoopButtonShowsProgressAndRemainingTimeOfTheCurrentPass()
    {
        var display = new PlaybackDisplay("Bed");
        var state = CartButtonState.Resolve(true, display, Snapshot(PlayerState.Playing, 25, 10, display), loop: true);
        Assert.Equal(CartButtonPhase.Playing, state.Phase);
        Assert.Equal(.5, state.Progress, 3);
        Assert.Equal(TimeSpan.FromSeconds(5), state.Remaining);

        var plain = CartButtonState.Resolve(true, display, Snapshot(PlayerState.Playing, 25, 10, display));
        Assert.Equal(1, plain.Progress);
        Assert.Equal(TimeSpan.Zero, plain.Remaining);
    }

    [Fact]
    public void OnlyLoopCellsCarryTheLoopBadge()
    {
        var button = new CartButtonViewModel(1, 0, 0);
        button.Assign(new AntennaLive.Data.CartSlot(0, 0, 1, "a.wav", "A", null, TimeSpan.FromSeconds(3), null, CartButtonMode.Loop));
        Assert.True(button.IsLoop);
        var display = button.Display;
        button.SetMode(CartButtonMode.Toggle);
        Assert.False(button.IsLoop);
        Assert.True(button.IsToggleMode);
        Assert.Same(display, button.Display);
    }
}

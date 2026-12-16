using AntennaLive.Audio;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartridgeLogicTests : IDisposable
{
    private static readonly TimeSpan Ten = TimeSpan.FromSeconds(10);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private static PlayerSnapshot Snapshot(PlaybackDisplay? display, PlayerState state, double seconds) =>
        new(state, (long)(seconds * Player.SampleRate), Ten, 0, false) { Display = display };

    [Fact]
    public void AnUnassignedCartridgeIsEmpty() =>
        Assert.Equal(CartridgePhase.Empty, CartridgeState.Resolve(false, null, default, Ten).Phase);

    [Fact]
    public void AnAssignedCartridgeTheLaneDoesNotCarryIsUnavailable()
    {
        var display = new PlaybackDisplay("A");
        var state = CartridgeState.Resolve(true, display, Snapshot(new PlaybackDisplay("A"), PlayerState.Loaded, 0), Ten);
        Assert.Equal(CartridgePhase.Unavailable, state.Phase);
        Assert.Equal(Ten, state.Remaining);
    }

    [Theory]
    [InlineData(PlayerState.Loaded, CartridgePhase.Ready)]
    [InlineData(PlayerState.Played, CartridgePhase.Ready)]
    [InlineData(PlayerState.Playing, CartridgePhase.Playing)]
    [InlineData(PlayerState.Ending, CartridgePhase.Ending)]
    [InlineData(PlayerState.Paused, CartridgePhase.Paused)]
    public void PhaseFollowsThePlayerState(PlayerState player, CartridgePhase expected)
    {
        var display = new PlaybackDisplay("A");
        Assert.Equal(expected, CartridgeState.Resolve(true, display, Snapshot(display, player, 2.5), Ten).Phase);
    }

    [Fact]
    public void PlayingReportsTheRemainingTimeAndProgress()
    {
        var display = new PlaybackDisplay("A");
        var state = CartridgeState.Resolve(true, display, Snapshot(display, PlayerState.Playing, 2.5), Ten);
        Assert.Equal(TimeSpan.FromSeconds(7.5), state.Remaining);
        Assert.Equal(.25, state.Progress, 3);
        Assert.True(state.IsOnAir);
        Assert.True(state.IsLocked);
    }

    [Fact]
    public void PausedIsLockedButNotOnAirAndReadyIsNeither()
    {
        var display = new PlaybackDisplay("A");
        var paused = CartridgeState.Resolve(true, display, Snapshot(display, PlayerState.Paused, 1), Ten);
        var ready = CartridgeState.Resolve(true, display, Snapshot(display, PlayerState.Loaded, 0), Ten);
        Assert.True(paused.IsLocked);
        Assert.False(paused.IsOnAir);
        Assert.False(ready.IsLocked);
    }

    [Theory]
    [InlineData(0, "0:00.0")]
    [InlineData(5.99, "0:05.9")]
    [InlineData(134.6, "2:14.6")]
    [InlineData(-3, "0:00.0")]
    public void TheCounterShowsTenthsWithoutRoundingUp(double seconds, string expected) =>
        Assert.Equal(expected, CartridgeState.Format(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public async Task TheCountDefaultsToSixIsPersistedAndStaysWithinFourAndEight()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var preferences = new CartridgePreferences(settings);
        Assert.True(await preferences.LoadAsync(default));
        Assert.Equal(6, preferences.Count);

        await preferences.SaveAsync(8, default);
        var reopened = new CartridgePreferences(settings);
        await reopened.LoadAsync(default);
        Assert.Equal(8, reopened.Count);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => preferences.SaveAsync(3, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => preferences.SaveAsync(9, default));

        await settings.SetAsync(CartridgePreferences.Key, "12", default);
        var invalid = new CartridgePreferences(settings);
        Assert.False(await invalid.LoadAsync(default));
        Assert.Equal(6, invalid.Count);
    }

    [Fact]
    public void TheSearchRuleMatchesEveryWordOnTitleArtistCategoryOrYear()
    {
        string[] words = MediaSearch.Words("  interview  2024 ");
        Assert.True(MediaSearch.Matches("Interview maire", "Radio", "Rubrique", 2024, words));
        Assert.False(MediaSearch.Matches("Interview maire", "Radio", "Chroniques", 2023, words));
        Assert.True(MediaSearch.Matches("Jingle", null, "Élément", null, MediaSearch.Words("element")));
        Assert.True(MediaSearch.Matches("Titre", "Artiste", "Cat", 1999, []));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

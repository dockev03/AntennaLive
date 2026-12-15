using AntennaLive.Audio;
using AntennaLive.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class FadePreferencesTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private StudioDatabase Database => new(Path.Combine(directory.FullName, "studio.db"));

    [Fact]
    public async Task GlobalSettingsArePublishedAfterCommitAndRestoredForEveryPlayer()
    {
        await using var players = new StudioPlayers();
        var preferences = new FadePreferences(new SettingRepository(Database), players);
        var fades = new FadeSettings(TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(3), FadeCurve.EqualPower);
        await Assert.ThrowsAsync<SqliteException>(() => preferences.SaveAsync(fades, default));
        Assert.Same(FadeSettings.None, players.DefaultFades);

        await Database.InitializeAsync(default);
        Assert.True(await preferences.LoadAsync(default));
        Assert.Same(FadeSettings.None, players.DefaultFades);
        await preferences.SaveAsync(fades, default);
        await using var restarted = new StudioPlayers();
        var reloaded = new FadePreferences(new SettingRepository(Database), restarted);
        Assert.True(await reloaded.LoadAsync(default));
        foreach (var id in Enum.GetValues<PlayerId>())
        {
            Assert.Same(fades, players[id].DefaultFades);
            Assert.Equal(fades, restarted[id].DefaultFades);
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"FadeIn":"00:00:01","FadeOut":"00:00:02","Crossfade":"00:00:01","Curve":7}""")]
    [InlineData("""{"FadeIn":"-00:00:01","FadeOut":"00:00:02","Crossfade":"00:00:01","Curve":1}""")]
    public async Task InvalidSettingsDoNotPreventPlaybackOrOverwriteStoredData(string json)
    {
        await Database.InitializeAsync(default);
        var repository = new SettingRepository(Database);
        await repository.SetAsync(FadePreferences.Key, json, default);
        await using var players = new StudioPlayers();
        Assert.False(await new FadePreferences(repository, players).LoadAsync(default));
        Assert.Same(FadeSettings.None, players.DefaultFades);
        Assert.Equal(json, await repository.GetAsync(FadePreferences.Key, default));
    }

    public void Dispose() => directory.Delete(true);
}

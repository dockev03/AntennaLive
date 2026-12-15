using AntennaLive.Audio;
using AntennaLive.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RoutingSettingsTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private StudioDatabase Database => new(Path.Combine(directory.FullName, "studio.db"));

    [Fact]
    public async Task RoutingSurvivesRestartAndIsPublishedOnlyAfterSaving()
    {
        await using var players = new StudioPlayers();
        var settings = new RoutingSettings(new SettingRepository(Database), players);
        int[] routes = players.Routing.ToArray();
        routes[(int)PlayerId.Preview] = 29;
        var matrix = new RoutingMatrix(routes);
        await Assert.ThrowsAsync<SqliteException>(() => settings.SaveAsync(matrix, default));
        Assert.Same(RoutingMatrix.Default, players.Routing);

        await Database.InitializeAsync(default);
        Assert.True(await settings.LoadAsync(default));
        Assert.Same(RoutingMatrix.Default, players.Routing);
        await settings.SaveAsync(matrix, default);
        Assert.Same(matrix, players.Routing);

        await using var restarted = new StudioPlayers();
        var reloaded = new RoutingSettings(new SettingRepository(Database), restarted);
        Assert.True(await reloaded.LoadAsync(default));
        Assert.Equal(routes, restarted.Routing.ToArray());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[1,3]")]
    [InlineData("[1,1,5,7,9,11,13,15,17,19,21,23,25,27,31]")]
    public async Task InvalidRoutingIsReportedWithoutOverwritingIt(string json)
    {
        await Database.InitializeAsync(default);
        var repository = new SettingRepository(Database);
        await repository.SetAsync(RoutingSettings.Key, json, default);
        await using var players = new StudioPlayers();
        var settings = new RoutingSettings(repository, players);
        Assert.False(await settings.LoadAsync(default));
        Assert.Same(RoutingMatrix.Default, players.Routing);
        Assert.Equal(json, await repository.GetAsync(RoutingSettings.Key, default));
    }

    public void Dispose() => directory.Delete(true);
}

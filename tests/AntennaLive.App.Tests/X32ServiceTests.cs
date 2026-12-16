using System.Net;
using AntennaLive.Data;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class X32ServiceTests : IAsyncLifetime
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly FakeX32Console console = new();
    private readonly StudioDatabase database;
    private readonly X32Preferences preferences;
    private readonly X32Service service;

    public X32ServiceTests()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        preferences = new X32Preferences(new SettingRepository(database));
        service = new X32Service(console, preferences, TimeProvider.System, NullLogger<X32Service>.Instance);
    }

    [Fact]
    public async Task LinkFollowsTheSettingsWithoutRestartingTheApplication()
    {
        await database.InitializeAsync(default);
        await service.StartAsync(default);
        await Task.Delay(200);
        Assert.Empty(console.Runs); // Coupée par défaut : aucun accès réseau.

        await preferences.SaveConnectionAsync(true, null, default);
        await UntilAsync(() => console.Runs.Length == 1);
        await preferences.SaveConnectionAsync(true, IPAddress.Loopback, default);
        await UntilAsync(() => console.Runs.Length == 2);
        await preferences.SaveConnectionAsync(false, IPAddress.Loopback, default);
        await Task.Delay(200);
        Assert.Equal(["recherche", "127.0.0.1"], console.Runs);
        Assert.False(service.ExecuteTask!.IsCompleted);
    }

    [Fact]
    public async Task SavedSettingIsAppliedAtStartupAndAFailedLinkIsRetried()
    {
        await database.InitializeAsync(default);
        await new X32Preferences(new SettingRepository(database)).SaveConnectionAsync(true, IPAddress.Loopback, default);
        console.Failures = 1;
        await service.StartAsync(default);
        await UntilAsync(() => console.Runs.Length == 2);
        Assert.False(service.ExecuteTask!.IsCompleted);
    }

    [Fact]
    public async Task UnreadableDatabaseLeavesTheIntegrationOffAndTheServiceAlive()
    {
        await service.StartAsync(default);
        await Task.Delay(300);
        Assert.False(service.ExecuteTask!.IsCompleted);
        Assert.Empty(console.Runs);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 1000 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await service.StopAsync(default);
        service.Dispose();
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

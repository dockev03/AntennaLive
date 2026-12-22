using AntennaLive.Audio;
using AntennaLive.Data;
using AntennaLive.Integrations.X32;
using AntennaLive.Remote;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Supervision (INS-14, ADR-83) : traduction des états du studio et réglage local.</summary>
public sealed class HealthStudioTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("antennalive-health-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(directory, true);
    }

    [Theory]
    [InlineData(OutputMode.XUsb, false, HealthStatus.Ok, "xusb")]
    [InlineData(OutputMode.Mix, false, HealthStatus.Ok, "mix")]
    [InlineData(OutputMode.Mix, true, HealthStatus.Degraded, "fallback")]
    [InlineData(OutputMode.Offline, false, HealthStatus.Down, "offline")]
    public void AudioFollowsTheOutputMode(OutputMode mode, bool fallback, HealthStatus status, string state) =>
        Assert.Equal(new HealthComponent(status, state),
            HealthProbe.Read(mode, fallback, X32Status.Disabled, AzuraCastStatus.Disabled).Audio);

    [Fact]
    public void IntegrationsFailOnlyWhenEnabledAndNotWorking()
    {
        foreach (var status in Enum.GetValues<X32Status>())
        {
            var expected = status switch
            {
                X32Status.Disabled => HealthStatus.Disabled,
                X32Status.Connected => HealthStatus.Ok,
                _ => HealthStatus.Down
            };
            Assert.Equal(expected, HealthProbe.Read(OutputMode.XUsb, false, status, AzuraCastStatus.Disabled).X32.Status);
        }
        foreach (var status in Enum.GetValues<AzuraCastStatus>())
        {
            var expected = status switch
            {
                AzuraCastStatus.Disabled => HealthStatus.Disabled,
                AzuraCastStatus.Online => HealthStatus.Ok,
                _ => HealthStatus.Down
            };
            Assert.Equal(expected, HealthProbe.Read(OutputMode.XUsb, false, X32Status.Disabled, status).AzuraCast.Status);
        }
    }

    [Fact]
    public async Task TheTokenIsShownOnceAndNeverStored()
    {
        var database = new StudioDatabase(Path.Combine(directory, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var preferences = new HealthPreferences(settings);
        await preferences.LoadAsync(default);
        Assert.False(preferences.Current.Enabled);

        string token = (await preferences.SaveAsync(true, 8444, newToken: false, default))!;
        Assert.DoesNotContain(token, await settings.GetAsync(HealthPreferences.Key, default));
        Assert.Null(await preferences.SaveAsync(true, 8500, newToken: false, default));
        string renewed = (await preferences.SaveAsync(true, 8500, newToken: true, default))!;
        Assert.NotEqual(token, renewed);

        var reread = new HealthPreferences(settings);
        await reread.LoadAsync(default);
        Assert.Equal(preferences.Current, reread.Current);
        Assert.True(HealthToken.Matches($"Bearer {renewed}", reread.Current.TokenHash));
    }

    [Fact]
    public async Task AnUnreadableSettingKeepsTheEndpointClosed()
    {
        var database = new StudioDatabase(Path.Combine(directory, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        await settings.SetAsync(HealthPreferences.Key, """{"Enabled":true,"Port":8444}""", default); // Activée sans jeton.
        var preferences = new HealthPreferences(settings);

        await preferences.LoadAsync(default);

        Assert.True(preferences.LoadFailed);
        Assert.False(preferences.Current.Enabled);
    }

    [Fact]
    public void TheMonitorMayReachTheStudioFromAnotherPrivateNetworkOnly()
    {
        string arguments = WindowsFirewall.AddArguments("C:\\AntennaLive.exe", FirewallRule.Health(8444));

        Assert.Contains("remoteip=10.0.0.0/8,172.16.0.0/12,192.168.0.0/16", arguments);
        Assert.Contains("profile=private", arguments);
        Assert.Contains("remoteip=localsubnet", WindowsFirewall.AddArguments("C:\\AntennaLive.exe", 8443));
    }
}

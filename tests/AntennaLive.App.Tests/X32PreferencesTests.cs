using System.Net;
using AntennaLive.Audio;
using AntennaLive.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class X32PreferencesTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioDatabase database;
    private readonly SettingRepository settings;

    public X32PreferencesTests()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        settings = new SettingRepository(database);
    }

    [Fact]
    public async Task DefaultsKeepTheIntegrationOffWithTheAgreedChannels()
    {
        await database.InitializeAsync(default);
        var preferences = new X32Preferences(settings);
        Assert.True(await preferences.LoadConnectionAsync(default));
        Assert.True(await preferences.LoadChannelsAsync(default));
        Assert.False(preferences.Enabled);
        Assert.Null(preferences.Address);
        Assert.Equal(5, preferences.ThresholdPercent);
        Assert.Equal(9, preferences.Channels[PlayerId.DeckA]);
        Assert.Null(preferences.Channels[PlayerId.DeckB]);
        Assert.Equal(13, preferences.Channels[PlayerId.Cartridge1]);
        Assert.Equal(18, preferences.Channels[PlayerId.Cartridge6]);
        Assert.Null(preferences.Channels[PlayerId.Cartridge7]);
        Assert.Null(preferences.Channels[PlayerId.WallA]);
    }

    [Fact]
    public async Task SettingsSurviveRestartAndArePublishedOnlyAfterSaving()
    {
        var preferences = new X32Preferences(settings);
        int changes = 0;
        preferences.ConnectionChanged += () => changes++;
        var map = new X32ChannelMap([1, 2, 3, null, 5, null, 7, null, 9, 32]);
        await Assert.ThrowsAsync<SqliteException>(() => preferences.SaveConnectionAsync(true, IPAddress.Loopback, default));
        await Assert.ThrowsAsync<SqliteException>(() => preferences.SaveChannelsAsync(map, 20, false, [4], default));
        Assert.True(preferences.FaderStart);
        Assert.False(preferences.Enabled);
        Assert.Same(X32ChannelMap.Default, preferences.Channels);
        Assert.Equal(0, changes);

        await database.InitializeAsync(default);
        await preferences.SaveConnectionAsync(true, IPAddress.Parse("192.168.1.50"), default);
        await preferences.SaveChannelsAsync(map, 20, false, [4, 30], default);
        Assert.Equal(1, changes);

        var restarted = new X32Preferences(settings);
        Assert.True(await restarted.LoadConnectionAsync(default));
        Assert.True(await restarted.LoadChannelsAsync(default));
        Assert.True(restarted.Enabled);
        Assert.Equal("192.168.1.50", restarted.Address?.ToString());
        Assert.Equal(map.ToArray(), restarted.Channels.ToArray());
        Assert.Equal(20, restarted.ThresholdPercent);
        Assert.False(restarted.FaderStart);
        Assert.Equal([4, 30], restarted.Microphones);
    }

    [Fact]
    public async Task SettingSavedBeforeFaderStartIsStillRead()
    {
        await database.InitializeAsync(default);
        await settings.SetAsync(X32Preferences.ChannelsKey,
            """{"Channels":[9,10,13,14,15,16,17,18,null,null],"ThresholdPercent":8}""", default);
        var preferences = new X32Preferences(settings);
        int changes = 0;
        preferences.ChannelsChanged += () => changes++;
        Assert.True(await preferences.LoadChannelsAsync(default));
        Assert.Equal(8, preferences.ThresholdPercent);
        Assert.True(preferences.FaderStart);
        Assert.Empty(preferences.Microphones);
        Assert.Equal(1, changes);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"Enabled":true,"Address":"console"}""")]
    [InlineData("""{"Enabled":true,"Address":"255.255.255.255"}""")]
    public async Task InvalidConnectionIsReportedAndIgnored(string json)
    {
        await database.InitializeAsync(default);
        await settings.SetAsync(X32Preferences.ConnectionKey, json, default);
        var preferences = new X32Preferences(settings);
        Assert.False(await preferences.LoadConnectionAsync(default));
        Assert.False(preferences.Enabled);
        Assert.Equal(json, await settings.GetAsync(X32Preferences.ConnectionKey, default));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"Channels":[9,13],"ThresholdPercent":5}""")]
    [InlineData("""{"Channels":[9,9,13,14,15,16,17,18,null,null],"ThresholdPercent":5}""")]
    [InlineData("""{"Channels":[33,null,13,14,15,16,17,18,null,null],"ThresholdPercent":5}""")]
    [InlineData("""{"Channels":[0,null,13,14,15,16,17,18,null,null],"ThresholdPercent":5}""")]
    [InlineData("""{"Channels":[9,null,13,14,15,16,17,18,null,null],"ThresholdPercent":0}""")]
    [InlineData("""{"Channels":[9,null,13,14,15,16,17,18,null,null],"ThresholdPercent":96}""")]
    [InlineData("""{"Channels":[9,null,13,14,15,16,17,18,null,null],"ThresholdPercent":5,"Microphones":[9]}""")]
    [InlineData("""{"Channels":[9,null,13,14,15,16,17,18,null,null],"ThresholdPercent":5,"Microphones":[1,1]}""")]
    [InlineData("""{"Channels":[9,null,13,14,15,16,17,18,null,null],"ThresholdPercent":5,"Microphones":[33]}""")]
    public async Task InvalidChannelsAreReportedAndIgnored(string json)
    {
        await database.InitializeAsync(default);
        await settings.SetAsync(X32Preferences.ChannelsKey, json, default);
        var preferences = new X32Preferences(settings);
        Assert.False(await preferences.LoadChannelsAsync(default));
        Assert.Same(X32ChannelMap.Default, preferences.Channels);
        Assert.Equal(5, preferences.ThresholdPercent);
    }

    [Theory]
    [InlineData("", true, null)]
    [InlineData(null, true, null)]
    [InlineData(" 192.168.1.50 ", true, "192.168.1.50")]
    [InlineData("127.0.0.1", true, "127.0.0.1")]
    [InlineData("10.1", false, null)]
    [InlineData("192.168.01.5", false, null)]
    [InlineData("0.0.0.0", false, null)]
    [InlineData("224.0.0.1", false, null)]
    [InlineData("255.255.255.255", false, null)]
    [InlineData("::1", false, null)]
    [InlineData("x32.local", false, null)]
    public void OnlyCompleteUnicastAddressesAreAccepted(string? text, bool valid, string? expected)
    {
        Assert.Equal(valid, X32Preferences.TryParseAddress(text, out var address));
        Assert.Equal(expected, address?.ToString());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

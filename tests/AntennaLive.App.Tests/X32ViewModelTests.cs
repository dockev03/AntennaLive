using System.Net;
using AntennaLive.Audio;
using AntennaLive.Data;
using AntennaLive.Integrations.X32;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class X32ViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly FakeX32Console console = new();
    private readonly StudioDatabase database;
    private readonly SettingRepository settings;
    private readonly X32Preferences preferences;
    private readonly X32Channels channels;
    private readonly X32ViewModel model;

    public X32ViewModelTests()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        settings = new SettingRepository(database);
        preferences = new X32Preferences(settings);
        channels = new X32Channels(console, preferences, TimeProvider.System);
        model = new X32ViewModel(preferences, new X32StatusViewModel(console), channels);
    }

    [Fact]
    public async Task FaderStartAndMicrophonesAreSavedAndShownAgain()
    {
        await database.InitializeAsync(default);
        Assert.True(model.FaderStart);
        Assert.DoesNotContain(model.Microphones, choice => choice.IsSelected);
        model.FaderStart = false;
        model.Microphones[0].IsSelected = model.Microphones[2].IsSelected = true;
        await model.SaveChannelsAsync(default);
        Assert.Equal(Strings.Saved, model.ChannelsNote);

        var reopened = new X32ViewModel(new X32Preferences(settings), new X32StatusViewModel(console), channels);
        await reopened.LoadAsync(default);
        Assert.False(reopened.FaderStart);
        Assert.Equal([1, 3], reopened.Microphones.Where(choice => choice.IsSelected).Select(choice => choice.Channel));
        reopened.Close();
    }

    [Fact]
    public async Task ChannelOfAPlayerCannotBeAMicrophone()
    {
        await database.InitializeAsync(default);
        model.Microphones[12].IsSelected = true;
        await model.SaveChannelsAsync(default);
        Assert.Equal(string.Format(X32Text.MicrophoneConflict, 13), model.ChannelsNote);
        Assert.Empty(preferences.Microphones);
    }

    [Fact]
    public void LinkedChannelsAreReportedUntilTheScreenCloses()
    {
        int notifications = 0;
        model.PropertyChanged += (_, e) => notifications += e.PropertyName == nameof(model.LinkWarning) ? 1 : 0;
        Assert.Equal("", model.LinkWarning);
        console.Send(X32Parameter.Link, 13, 1);
        console.Send(X32Parameter.Link, 15, 1);
        Assert.Equal(string.Format(X32Text.LinkWarning, "14, 16"), model.LinkWarning);
        Assert.Equal(2, notifications);
        model.Close();
        console.Send(X32Parameter.Link, 13, 0);
        Assert.Equal(2, notifications);
    }

    [Fact]
    public void IndicatorTextFollowsTheConsole()
    {
        int notifications = 0;
        model.Status.PropertyChanged += (_, _) => notifications++;
        var found = new IPEndPoint(IPAddress.Parse("192.168.1.50"), X32Client.Port);
        Assert.Equal("X32 · DÉSACTIVÉE", model.Status.Text);
        console.Set(new X32ConsoleState(X32Status.Searching));
        Assert.Equal("X32 · RECHERCHE…", model.Status.Text);
        Assert.Equal(X32Text.SearchDetail, model.Status.Detail);
        console.Set(new X32ConsoleState(X32Status.Connected, found, "X32", "4.06"));
        Assert.Equal("X32 · CONNECTÉE", model.Status.Text);
        Assert.Equal("X32 à l'adresse 192.168.1.50, firmware 4.06", model.Status.Detail);
        console.Set(new X32ConsoleState(X32Status.Offline, found, "X32", "4.06"));
        Assert.Equal("X32 · HORS LIGNE", model.Status.Text);
        Assert.Contains("192.168.1.50", model.Status.Detail);
        Assert.Equal(3, notifications);
    }

    [Fact]
    public async Task ChannelsAreShownThenSavedPerPlayer()
    {
        await database.InitializeAsync(default);
        await model.LoadAsync(default);
        Assert.Equal([9, 0, 13, 14, 15, 16, 17, 18, 0, 0], model.Rows.Select(row => row.ChannelIndex));
        Assert.Equal("5", model.Threshold);
        model.Rows[1].ChannelIndex = 10;
        model.Rows[2].ChannelIndex = 0;
        model.Threshold = "12";
        await model.SaveChannelsAsync(default);
        Assert.Equal(Strings.Saved, model.ChannelsNote);
        Assert.Equal(10, preferences.Channels[PlayerId.DeckB]);
        Assert.Null(preferences.Channels[PlayerId.Cartridge1]);
        Assert.Equal(12, preferences.ThresholdPercent);
    }

    [Fact]
    public async Task DuplicateChannelIsNamedAndNothingIsSaved()
    {
        await database.InitializeAsync(default);
        model.Rows[1].ChannelIndex = 14;
        await model.SaveChannelsAsync(default);
        Assert.Equal(string.Format(X32Text.DuplicateChannel, 14), model.ChannelsNote);
        Assert.Null(await settings.GetAsync(X32Preferences.ChannelsKey, default));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("96")]
    [InlineData("-5")]
    [InlineData("5,5")]
    public async Task InvalidThresholdIsRefused(string threshold)
    {
        await database.InitializeAsync(default);
        model.Threshold = threshold;
        await model.SaveChannelsAsync(default);
        Assert.Equal(X32Text.InvalidThreshold, model.ChannelsNote);
        Assert.Null(await settings.GetAsync(X32Preferences.ChannelsKey, default));
    }

    [Fact]
    public async Task InvalidAddressKeepsTheInputAndTheSavedConnection()
    {
        await database.InitializeAsync(default);
        model.Enabled = true;
        model.Address = "192.168.1";
        await model.SaveConnectionAsync(default);
        Assert.Equal(X32Text.InvalidAddress, model.ConnectionNote);
        Assert.Equal("192.168.1", model.Address);
        Assert.False(preferences.Enabled);
        model.Address = " 192.168.1.50 ";
        await model.SaveConnectionAsync(default);
        Assert.Equal(Strings.Saved, model.ConnectionNote);
        Assert.Equal("192.168.1.50", model.Address);
        Assert.True(preferences.Enabled);
    }

    [Fact]
    public async Task InvalidStoredSettingAndUnavailableDatabaseAreReported()
    {
        await model.LoadAsync(default);
        Assert.Equal(X32Text.LoadError, model.ConnectionNote);
        await model.SaveConnectionAsync(default);
        Assert.Equal(Strings.SaveError, model.ConnectionNote);
        await database.InitializeAsync(default);
        await settings.SetAsync(X32Preferences.ChannelsKey, "{}", default);
        await model.LoadAsync(default);
        Assert.Equal("", model.ConnectionNote);
        Assert.Equal(X32Text.InvalidSetting, model.ChannelsNote);
    }

    public void Dispose()
    {
        channels.Dispose();
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

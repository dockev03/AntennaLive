using AntennaLive.Data;
using AntennaLive.Integrations.X32;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class MicOnAirTests : IAsyncLifetime
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly FakeX32Console console = new();
    private readonly ManualTime clock = new();
    private readonly X32Preferences preferences;
    private readonly X32Channels channels;
    private readonly MicOnAir mic;
    private readonly StudioDatabase database;

    public MicOnAirTests()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        preferences = new X32Preferences(new SettingRepository(database));
        channels = new X32Channels(console, preferences, clock);
        mic = new MicOnAir(console, channels, preferences, clock);
    }

    public async Task InitializeAsync()
    {
        await database.InitializeAsync(default);
        await preferences.SaveChannelsAsync(X32ChannelMap.Default, 5, true, [1, 2], default);
    }

    private void Open(int channel)
    {
        console.Send(X32Parameter.On, channel, 1);
        console.Fader(channel, .7f);
    }

    [Fact]
    public async Task IndicatorIsHiddenWithoutConsoleOrMicrophone()
    {
        Assert.Equal(MicState.Unused, mic.State);
        console.Connect();
        Assert.Equal(MicState.Closed, mic.State);
        await preferences.SaveChannelsAsync(X32ChannelMap.Default, 5, true, [], default);
        Assert.Equal(MicState.Unused, mic.State);
        Assert.Equal("", mic.Text);
    }

    [Fact]
    public void MicrophoneIsOpenOnlyWithBothOnAndARaisedFader()
    {
        console.Connect();
        console.Fader(1, .7f);
        Assert.Equal(MicState.Closed, mic.State);
        console.Send(X32Parameter.On, 1, 1);
        Assert.Equal(MicState.Open, mic.State);
        console.Send(X32Parameter.On, 1, 0);
        Assert.Equal(MicState.Closed, mic.State);
        console.Send(X32Parameter.On, 3, 1); // Pas un micro.
        console.Fader(3, .7f);
        Assert.Equal(MicState.Closed, mic.State);
    }

    [Fact]
    public void CounterRunsFromTheFirstOpenMicrophoneToTheLastClosedThenRestarts()
    {
        console.Connect();
        Open(1);
        clock.Advance(65);
        Assert.Equal("ON AIR 01:05", mic.Text);
        Open(2);
        console.Send(X32Parameter.On, 1, 0);
        clock.Advance(10);
        Assert.Equal("ON AIR 01:15", mic.Text);
        console.Send(X32Parameter.On, 2, 0);
        Assert.Equal(TimeSpan.Zero, mic.Elapsed);
        Assert.Equal(X32Text.MicClosed, mic.Text);
        clock.Advance(30);
        console.Send(X32Parameter.On, 2, 1);
        clock.Advance(2);
        Assert.Equal("ON AIR 00:02", mic.Text);
        clock.Advance(3600);
        Assert.Equal("ON AIR 60:02", mic.Text);
    }

    [Fact]
    public void UnreachableConsoleIsNeverShownAsAClosedMicrophone()
    {
        console.Set(new X32ConsoleState(X32Status.Searching));
        Assert.Equal(MicState.Unknown, mic.State);
        console.Set(new X32ConsoleState(X32Status.Connected)); // Connectée, positions pas encore reçues.
        Assert.Equal(MicState.Unknown, mic.State);
        console.Connect();
        Open(1);
        console.Set(new X32ConsoleState(X32Status.Offline));
        Assert.Equal(X32Text.MicUnknown, mic.Text);
        Assert.Equal(TimeSpan.Zero, mic.Elapsed);
        console.Connect(raised: [1], on: [1]); // Toujours ouvert au retour : repère du compteur perdu, il repart de zéro.
        clock.Advance(3);
        Assert.Equal("ON AIR 00:03", mic.Text);
    }

    [Fact]
    public void RefreshNotifiesOncePerDisplayedSecond()
    {
        console.Connect();
        Open(1);
        mic.Refresh();
        int notifications = 0;
        mic.PropertyChanged += (_, _) => notifications++;
        for (int i = 0; i < 20; i++)
        {
            clock.Advance(.1);
            mic.Refresh();
        }
        Assert.Equal(2, notifications);
    }

    public Task DisposeAsync()
    {
        mic.Dispose();
        channels.Dispose();
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
        return Task.CompletedTask;
    }

    private sealed class ManualTime : TimeProvider
    {
        private long ticks = TimeSpan.TicksPerDay;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref ticks);
        public void Advance(double seconds) => Interlocked.Add(ref ticks, TimeSpan.FromSeconds(seconds).Ticks);
    }
}

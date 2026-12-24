using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

[Collection(nameof(RenderProbe))]
public sealed class MediaValidityPlaybackTests : IAsyncDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 18);
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly MidnightTime time = new();
    private readonly StudioPlayers studio;

    public MediaValidityPlaybackTests() => studio = new StudioPlayers(time);

    [Fact]
    public void ValidityBeginsAtLocalMidnightAndIncludesTheWholeLastDay()
    {
        studio.SetMediaValidity(new Dictionary<long, MediaValidity>
        {
            [1] = new(Day, Day),
            [2] = new(Day.AddDays(1), null),
            [3] = new(null, Day)
        });
        Assert.True(studio.CanStartMedia(1));
        Assert.False(studio.CanStartMedia(2));
        Assert.True(studio.CanStartMedia(3));

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(studio.CanStartMedia(1));
        Assert.True(studio.CanStartMedia(2));
        Assert.False(studio.CanStartMedia(3));
        Assert.True(studio.CanStartMedia(4));
    }

    [Fact]
    public void ClockCorrectionReanchorsTheBroadcastDeadline()
    {
        studio.SetMediaValidity(1, new(null, Day));
        Assert.True(studio.CanStartMedia(1));
        time.ClockCorrection = TimeSpan.FromMinutes(2);
        studio.SynchronizeMediaValidity();
        Assert.False(studio.CanStartMedia(1));
    }

    [Fact]
    public async Task ACartoucheAlreadyOnAirContinuesButCannotRestartAfterMidnight()
    {
        var player = studio[PlayerId.Cartridge1];
        await player.LoadAsync(Wave("cartridge"), default, display: new("Cartouche") { MediaId = 1 });
        studio.SetMediaValidity(new Dictionary<long, MediaValidity> { [1] = new(null, Day) });
        Assert.True(player.TryPlay());
        Assert.Contains(Read(), value => value == .25f);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains(Read(), value => value == .25f);

        Assert.True(player.TryPause());
        Assert.True(player.TryPlay());
        Assert.All(Read(), value => Assert.Equal(0f, value));
        Assert.Equal(PlayerState.Paused, player.Snapshot.State);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AnExpiredPreparedRundownLaunchNeverCutsTheCurrentTrack(bool hard, bool immediate)
    {
        var first = await PrepareAsync(1, PlayerId.DeckA);
        var next = await PrepareAsync(2, PlayerId.DeckB);
        studio.SetMediaValidity(new Dictionary<long, MediaValidity> { [2] = new(null, Day) });
        studio.StartRundownNow(new(null, first, RundownTransition.Auto, true));
        Assert.Contains(Read(), value => value == .25f);

        var launch = new RundownLaunch(first, next, RundownTransition.Cut, true);
        if (hard)
            studio.SetFixedLaunch(first, next, TimeSpan.FromSeconds(1));
        else if (immediate)
            studio.StartRundownNow(launch);
        else
            studio.SetRundownLaunch(launch);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains(Read(), value => value == .25f);
        Assert.False(next.Started);
        Assert.Equal(PlayerState.Playing, studio[PlayerId.DeckA].Snapshot.State);
    }

    [Fact]
    public async Task CheckingAnExpiredRundownLaunchDoesNotAllocateInRender()
    {
        var next = await PrepareAsync(1, PlayerId.DeckA);
        studio.SetMediaValidity(1, new(null, Day));
        time.Advance(TimeSpan.FromSeconds(1));
        var samples = new float[256 * RoutingMatrix.ChannelCount];
        var launch = new RundownLaunch(null, next, RundownTransition.Auto, true);

        long allocated = await RenderProbe.MeasureAsync(
            () => studio.SetRundownLaunch(launch),
            () => studio.Read(MemoryMarshal.AsBytes(samples.AsSpan())));

        Assert.Equal(0, allocated);
        Assert.False(next.Started);
    }

    [Fact]
    public async Task AQueuedReplacementThatExpiresLeavesTheActiveCartWallOrBackupSoundPlaying()
    {
        var player = studio[PlayerId.DeckA];
        await player.LoadAsync(Wave("current"), default);
        Assert.True(player.TryPlay());
        Read();
        studio.SetMediaValidity(new Dictionary<long, MediaValidity> { [2] = new(null, Day) });
        await player.PlayReplacingAsync(Wave("expired"), default, new("Next") { MediaId = 2 }, false, default);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains(Read(), value => value == .25f);
        Assert.Null(player.Snapshot.Display?.MediaId);
        Assert.True(player.Snapshot.Position > TimeSpan.FromSeconds(256d / Player.SampleRate));
    }

    private Task<RundownAudio> PrepareAsync(long id, PlayerId deck) =>
        studio.PrepareRundownAsync(deck, new(id, Wave(deck.ToString()), "Titre", null, null, null, null,
            TimeSpan.FromSeconds(1).Ticks, null), new("Titre") { MediaId = id }, default);

    private string Wave(string name)
    {
        string path = Path.Combine(folder.FullName, name + ".wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        var samples = Enumerable.Repeat(.25f, Player.SampleRate * 2).ToArray();
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    private float[] Read()
    {
        var samples = new float[256 * RoutingMatrix.ChannelCount];
        studio.Read(MemoryMarshal.AsBytes(samples.AsSpan()));
        return samples;
    }

    public async ValueTask DisposeAsync()
    {
        await studio.DisposeAsync();
        folder.Delete(true);
    }

    private sealed class MidnightTime : TimeProvider
    {
        private static readonly DateTimeOffset Start = new(2026, 12, 18, 22, 59, 59, TimeSpan.Zero);
        private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Studio", TimeSpan.FromHours(1), "Studio", "Studio");
        private long ticks;
        public override TimeZoneInfo LocalTimeZone => Zone;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public TimeSpan ClockCorrection { get; set; }
        public override DateTimeOffset GetUtcNow() => Start.AddTicks(ticks) + ClockCorrection;
        public void Advance(TimeSpan span) => ticks += span.Ticks;
    }
}

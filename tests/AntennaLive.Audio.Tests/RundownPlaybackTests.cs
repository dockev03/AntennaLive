using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

[Collection(nameof(RenderProbe))]
public sealed class RundownPlaybackTests : IAsyncDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers studio = new();

    [Theory]
    [InlineData(RundownTransition.Auto, false)]
    [InlineData(RundownTransition.Cut, true)]
    public async Task SegueAfterCueInStartsAtExactFrame(RundownTransition transition, bool cut)
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 14,
            new(CueIn: Time(2), Segue: Time(6), CueOut: Time(10)));
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 12);
        Start(first, next, transition);
        var samples = Read(10);
        Assert.Equal(cut
            ? [.5f, .5f, .5f, .5f, 0, 0, 0, 0, 0, 0]
            : new[] { .5f, .5f, .5f, .5f, .5f, .5f, .5f, .5f, 0, 0 }, Pair(samples, PlayerId.DeckA));
        Assert.Equal([0, 0, 0, 0, .25f, .25f, .25f, .25f, .25f, .25f], Pair(samples, PlayerId.DeckB));
    }

    [Theory]
    [InlineData(RundownTransition.Auto)]
    [InlineData(RundownTransition.Cut)]
    [InlineData(RundownTransition.Stop)]
    public async Task AutomaticContinuationWithoutSegueStartsAtExclusiveCueOut(RundownTransition transition)
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 14, new(CueOut: Time(5)));
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 12);
        Start(first, next, transition);
        var samples = Read(8);
        Assert.Equal([.5f, .5f, .5f, .5f, .5f, 0, 0, 0], Pair(samples, PlayerId.DeckA));
        Assert.Equal([0, 0, 0, 0, 0, .25f, .25f, .25f], Pair(samples, PlayerId.DeckB));
    }

    [Theory]
    [InlineData(FadeCurve.Linear)]
    [InlineData(FadeCurve.EqualPower)]
    public async Task FadeStartsBeforeTheEndAndUsesBothExclusivePairs(FadeCurve curve)
    {
        studio.DefaultFades = new(default, default, Time(5), curve);
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 8);
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 3);
        Start(first, next, RundownTransition.Fade);
        var samples = Read(9);
        float midpoint = curve == FadeCurve.Linear ? .5f : MathF.Sqrt(.5f);
        var a = Pair(samples, PlayerId.DeckA);
        var b = Pair(samples, PlayerId.DeckB);
        Assert.Equal([.5f, .5f, .5f, .5f, .5f, .5f], a[..6]);
        Assert.Equal([0, 0, 0, 0, 0, 0], b[..6]);
        Assert.Equal(.5f * midpoint, a[6], 6);
        Assert.Equal(.25f * midpoint, b[6], 6);
        Assert.Equal(0, a[7]);
        Assert.Equal(.25f, b[7]);
        Assert.Equal(0, b[8]);
        var channels = new[] { studio.Routing[PlayerId.DeckA] - 1, studio.Routing[PlayerId.DeckB] - 1 };
        for (int i = 0; i < samples.Length; i++)
        {
            if (!channels.Contains(i % RoutingMatrix.ChannelCount))
                Assert.Equal(0, samples[i]);
        }
    }

    [Theory]
    [InlineData(1.08)]
    [InlineData(0.92)]
    public async Task AVarispeedDeckStartsTheNextAtTheMixPointInRealTime(double speed)
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 4000);
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 4000);
        Start(first, next, RundownTransition.Auto);
        Read(100);
        studio[PlayerId.DeckA].Speed = speed;
        Read(100);
        long position = studio[PlayerId.DeckA].Snapshot.Frames;

        var (_, b) = ReadDecks(5000);
        int expected = (int)Math.Ceiling((4000 - position) / speed);
        Assert.InRange(Array.FindIndex(b, sample => sample != 0), expected - 1, expected + 1);
        Assert.Equal(1, studio[PlayerId.DeckB].Snapshot.Speed);
    }

    [Fact]
    public async Task AFadeFromAVarispeedDeckLastsTheSameRealTimeOnBothDecks()
    {
        studio.DefaultFades = new(default, default, Time(480), FadeCurve.Linear);
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 4000);
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 4000);
        Start(first, next, RundownTransition.Fade);
        Read(100);
        studio[PlayerId.DeckA].Speed = 1.08;
        var (a, b) = ReadDecks(5000);
        int start = Array.FindIndex(b, sample => sample != 0);
        int end = Array.FindLastIndex(a, sample => sample != 0);
        Assert.InRange(end - start, 478, 482);
        // Le sortant descend sans saut : les trames déjà lues d'avance prennent elles aussi le fondu (léger dépassement
        // de l'interpolation cubique toléré à l'angle du début de fondu).
        for (int i = start; i <= end; i++)
            Assert.InRange(a[i - 1] - a[i], -0.001, 0.004);
    }

    [Fact]
    public async Task PauseFreezesTheBoundaryUntilExplicitResume()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 12, new(Segue: Time(4)));
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 12);
        Start(first, next, RundownTransition.Auto);
        Read(3);
        Assert.True(studio[PlayerId.DeckA].TryPause());
        Assert.All(Read(8), sample => Assert.Equal(0, sample));
        Assert.False(next.Started);
        Assert.True(studio[PlayerId.DeckA].TryPlay());
        Assert.Equal([0, .25f, .25f], Pair(Read(3), PlayerId.DeckB));
    }

    [Fact]
    public async Task DeviceLossClearsArmedLaunchBeforeOutputRestarts()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 12, new(Segue: Time(4)));
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 12);
        Start(first, next, RundownTransition.Auto);
        Read(3);
        studio.PauseAll();
        Assert.All(Read(8), sample => Assert.Equal(0, sample));
        Assert.True(studio[PlayerId.DeckA].TryPlay());
        Assert.All(Pair(Read(8), PlayerId.DeckB), sample => Assert.Equal(0, sample));
        Assert.False(next.Started);
    }

    [Fact]
    public async Task ImmediateStartPlaysOnTheNextBlockAndKeepsThePreparedChain()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 20);
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 4);
        var third = await PrepareAsync(PlayerId.DeckA, .125f, 20);
        studio.StartRundownNow(new RundownLaunch(null, first, RundownTransition.Auto, true));
        Assert.Equal([.5f, .5f], Pair(Read(2), PlayerId.DeckA));
        studio.SetRundownLaunch(new RundownLaunch(first, next, RundownTransition.Cut, false)
        {
            Following = new RundownLaunch(next, third, RundownTransition.Cut, false)
        });
        Assert.False(next.Started);
        studio.StartRundownNow(new RundownLaunch(first, next, RundownTransition.Cut, true));
        var samples = Read(6);
        Assert.Equal([0, 0, 0, 0, .125f, .125f], Pair(samples, PlayerId.DeckA));
        Assert.Equal([.25f, .25f, .25f, .25f, 0, 0], Pair(samples, PlayerId.DeckB));
    }

    [Fact]
    public async Task RefusedImmediateStartIsAbandonedNotDeferred()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 20);
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 20);
        studio.StartRundownNow(new RundownLaunch(null, first, RundownTransition.Auto, true));
        Read(2);
        Assert.True(studio[PlayerId.DeckA].TryPause());
        studio.StartRundownNow(new RundownLaunch(first, next, RundownTransition.Auto, true));
        Read(2);
        Assert.True(studio[PlayerId.DeckA].TryPlay());
        Read(4);
        Assert.False(next.Started);

        studio.StartRundownNow(new RundownLaunch(first, next, RundownTransition.Auto, true));
        studio.PauseAll(); // Perte de la sortie avant le bloc suivant.
        Read(4);
        Assert.False(next.Started);
    }

    [Fact]
    public async Task ImmediateStartDoesNotAllocateInTheCallback()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 20);
        var samples = new float[10 * RoutingMatrix.ChannelCount];
        long allocated = await RenderProbe.MeasureAsync(
            () =>
            {
                studio.Read([]);
                studio.StartRundownNow(new RundownLaunch(null, first, RundownTransition.Auto, true));
            },
            () => studio.Read(MemoryMarshal.AsBytes(samples.AsSpan())));
        Assert.Equal(0, allocated);
        Assert.True(first.Started);
    }

    [Fact]
    public async Task CancelledSuccessorDoesNotCutTheOnAirTrack()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 9, new(Segue: Time(3)));
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 12);
        Start(first, next, RundownTransition.Cut);
        Read(1);
        next.Cancel();
        var samples = Read(10);
        Assert.Equal([.5f, .5f, .5f, .5f, .5f, .5f, .5f, .5f, 0, 0], Pair(samples, PlayerId.DeckA));
        Assert.All(Pair(samples, PlayerId.DeckB), sample => Assert.Equal(0, sample));
    }

    [Fact]
    public async Task EditingAfterACommittedStartKeepsItPlayingAndReplacesTheFollowingLaunch()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 4, new(Segue: Time(2)));
        var committed = await PrepareAsync(PlayerId.DeckB, .25f, 6, new(Segue: Time(4)));
        var removed = await PrepareAsync(PlayerId.DeckA, .125f, 8);
        var replacement = await PrepareAsync(PlayerId.DeckA, .75f, 8);
        studio.SetRundownLaunch(new RundownLaunch(null, first, RundownTransition.Auto, true)
        {
            Following = new RundownLaunch(first, committed, RundownTransition.Cut, false)
            {
                Following = new RundownLaunch(committed, removed, RundownTransition.Cut, false)
            }
        });
        Read(3);
        Assert.True(committed.Started);

        studio.SetRundownLaunch(null);
        committed.Cancel();
        removed.Cancel();
        Assert.Equal([.25f, .25f, .25f], Pair(Read(3), PlayerId.DeckB));
        Assert.False(removed.Started);
        studio.SetRundownLaunch(new RundownLaunch(committed, replacement, RundownTransition.Cut, false));
        Assert.Equal([.75f, .75f], Pair(Read(2), PlayerId.DeckA));
        Assert.True(replacement.Started);
    }

    [Fact]
    public async Task PreparedLinksAdvanceWithinOneCallbackWithoutAllocations()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 2);
        var second = await PrepareAsync(PlayerId.DeckB, .25f, 3);
        var third = await PrepareAsync(PlayerId.DeckA, .125f, 4);
        studio.SetRundownLaunch(new RundownLaunch(null, first, RundownTransition.Auto, true)
        {
            Following = new RundownLaunch(first, second, RundownTransition.Auto, false)
            {
                Following = new RundownLaunch(second, third, RundownTransition.Auto, false)
            }
        });
        var samples = new float[10 * RoutingMatrix.ChannelCount];
        long allocated = await RenderProbe.MeasureAsync(
            () => studio.Read([]),
            () => studio.Read(MemoryMarshal.AsBytes(samples.AsSpan())));
        Assert.Equal(0, allocated);
        Assert.Equal([.5f, .5f, 0, 0, 0, .125f, .125f, .125f, .125f, 0], Pair(samples, PlayerId.DeckA));
        Assert.Equal([0, 0, .25f, .25f, .25f, 0, 0, 0, 0, 0], Pair(samples, PlayerId.DeckB));
        foreach (var audio in new[] { first, second, third })
        {
            Assert.True(studio.Starts.TryRead(out var entry));
            Assert.Same(audio.TrackDisplay, entry.Display);
        }
        Assert.False(studio.Starts.TryRead(out _));
    }

    [Theory]
    [InlineData(PlayerId.DeckA, false)]
    [InlineData(PlayerId.DeckB, false)]
    [InlineData(PlayerId.WallA, false)]
    [InlineData(PlayerId.Cartridge8, false)]
    [InlineData(PlayerId.DeckA, true)]
    public async Task JournalRecordsFreshStartsAndReplaysButNotPauseResumeOrPreview(PlayerId id, bool backup)
    {
        var fixture = await PrepareAsync(PlayerId.DeckA, .5f, 256);
        string path = fixture.TrackDisplay!.Title;
        var display = new PlaybackDisplay("Test") { MediaId = 42, IsBackup = backup };
        var player = studio[id];
        await player.LoadAsync(path, default, display: display);
        await studio[PlayerId.Preview].LoadAsync(path, default, display: display);
        Read(1);
        Assert.False(studio.Starts.TryRead(out _));
        Assert.True(studio[PlayerId.Preview].TryPlay());
        Assert.True(player.TryPlay());
        Read(1);
        Assert.True(studio.Starts.TryRead(out var first));
        Assert.Equal(id, first.Player);
        Assert.Same(display, first.Display);

        Assert.True(player.TryPause());
        Read(1);
        Assert.True(player.TryPlay());
        Read(1);
        Assert.False(studio.Starts.TryRead(out _));

        Assert.True(player.TryStop());
        Read(1);
        Assert.True(player.TryPlay());
        for (int attempt = 0; attempt < 100; attempt++)
        {
            Read(1);
            if (studio.Starts.TryRead(out var replay))
            {
                Assert.Same(display, replay.Display);
                Assert.False(studio.Starts.TryRead(out _));
                return;
            }
            await Task.Delay(1);
        }
        Assert.Fail("Playback did not restart.");
    }

    [Fact]
    public async Task JournalUsesTheInjectedClockAtRenderTimeAndOmitsFailedOpens()
    {
        var time = new JournalClock { Now = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.FromHours(1)) };
        await using var target = new StudioPlayers(clock: time);
        var fixture = await PrepareAsync(PlayerId.DeckA, .5f, 4);
        var player = target[PlayerId.DeckA];
        var display = new PlaybackDisplay("Test");
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            player.LoadAsync(Path.Combine(folder.FullName, "missing.wav"), default, display: display));
        target.Read(new byte[target.WaveFormat.BlockAlign]);
        Assert.False(target.Starts.TryRead(out _));
        await player.PlayReplacingAsync(fixture.TrackDisplay!.Title, default, display, false, default);
        time.Now = time.Now.AddMinutes(2);
        target.Read(new byte[target.WaveFormat.BlockAlign]);
        Assert.True(target.Starts.TryRead(out var start));
        Assert.Equal(time.Now.UtcTicks, start.At.UtcTicks);
        Assert.Equal(TimeSpan.Zero, start.At.Offset);
    }

    private sealed class JournalClock : IClock
    {
        public DateTimeOffset Now { get; set; }
    }

    [Fact]
    public async Task InternalMixSumsTheOverlapOfBothDecksAtTheExactFrame()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 8, new(Segue: Time(3)));
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 7);
        Start(first, next, RundownTransition.Auto);
        Assert.Equal([.5f, .5f, .5f, .75f, .75f, .75f, .75f, .75f, .25f, .25f, 0, 0], ReadMix(12));
    }

    [Theory]
    [InlineData(FadeCurve.Linear)]
    [InlineData(FadeCurve.EqualPower)]
    public async Task InternalMixCrossfadesBothDecks(FadeCurve curve)
    {
        studio.DefaultFades = new(default, default, Time(5), curve);
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 8);
        var next = await PrepareAsync(PlayerId.DeckB, .25f, 3);
        Start(first, next, RundownTransition.Fade);
        float midpoint = curve == FadeCurve.Linear ? .5f : MathF.Sqrt(.5f);
        var samples = ReadMix(9);
        Assert.Equal([.5f, .5f, .5f, .5f, .5f, .5f], samples[..6]);
        Assert.Equal(.75f * midpoint, samples[6], 6);
        Assert.Equal(.25f, samples[7], 6);
        Assert.Equal(0, samples[8]);
    }

    private float[] ReadMix(int frames)
    {
        var samples = new float[frames * 2];
        studio.MixProgram.Read(MemoryMarshal.AsBytes(samples.AsSpan()));
        return samples.Where((_, i) => i % 2 == 0).ToArray();
    }

    private void Start(RundownAudio first, RundownAudio next, RundownTransition transition) =>
        studio.SetRundownLaunch(new RundownLaunch(null, first, RundownTransition.Auto, true)
        {
            Following = new RundownLaunch(first, next, transition, false)
        });

    private async Task<RundownAudio> PrepareAsync(PlayerId deck, float level, int frames, PlaybackMarkers markers = default)
    {
        var path = Path.Combine(folder.FullName, Guid.NewGuid() + ".wav");
        using (var file = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            for (int i = 0; i < frames; i++)
            {
                file.WriteSample(level);
                file.WriteSample(0);
            }
        }
        return await studio.PrepareRundownAsync(deck,
            new MediaItem(1, path, path, null, null, null, null, Time(frames).Ticks, null) { Markers = markers },
            new PlaybackDisplay(path), CancellationToken.None);
    }

    private float[] Read(int frames)
    {
        var output = new float[frames * RoutingMatrix.ChannelCount];
        studio.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        return output;
    }

    // Par petits blocs : un seul grand tableau à 32 voies irait sur le tas des gros objets et ses GC fausseraient les
    // tests d'allocation qui tournent en parallèle.
    private (float[] A, float[] B) ReadDecks(int frames)
    {
        var a = new float[frames];
        var b = new float[frames];
        for (int done = 0; done < frames; done += 250)
        {
            var block = Read(Math.Min(250, frames - done));
            Pair(block, PlayerId.DeckA).CopyTo(a, done);
            Pair(block, PlayerId.DeckB).CopyTo(b, done);
        }
        return (a, b);
    }

    private float[] Pair(float[] output, PlayerId deck)
    {
        int channel = studio.Routing[deck] - 1;
        return output.Where((_, i) => i % RoutingMatrix.ChannelCount == channel).ToArray();
    }

    private static TimeSpan Time(int frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate);

    public async ValueTask DisposeAsync()
    {
        await studio.DisposeAsync();
        folder.Delete(true);
    }
}

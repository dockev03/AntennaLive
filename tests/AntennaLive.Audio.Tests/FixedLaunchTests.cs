using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Heure dure tenue par le rendu (CON-14) : horloge à une unité par trame, avancée à la main.</summary>
[Collection(nameof(RenderProbe))]
public sealed class FixedLaunchTests : IAsyncDisposable
{
    private const int Release = 14_400; // 300 ms
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly FrameClock clock = new();
    private readonly StudioPlayers studio;

    public FixedLaunchTests() => studio = new(clock);

    [Theory]
    [InlineData(PlayerId.DeckA, PlayerId.DeckB)]
    [InlineData(PlayerId.DeckB, PlayerId.DeckA)]
    public async Task StartsAtTheExactFrameAtFullLevelWhileTheOtherDeckFadesOut(PlayerId playing, PlayerId target)
    {
        var first = await PrepareAsync(playing, .5f, 2 * Release);
        var flash = await PrepareAsync(target, .25f, 2 * Release);
        Launch(null, first, true);
        studio.SetFixedLaunch(first, flash, Time(100));
        var samples = Read(100 + Release + 10);
        var cut = Pair(samples, playing);
        var started = Pair(samples, target);
        Assert.All(cut[..100], sample => Assert.Equal(.5f, sample));
        Assert.All(started[..100], sample => Assert.Equal(0, sample));
        Assert.All(started[100..], sample => Assert.Equal(.25f, sample));
        Assert.InRange(cut[100 + Release / 2], .01f, .49f);
        Assert.All(cut[(100 + Release)..], sample => Assert.Equal(0, sample));
    }

    [Fact]
    public async Task TheSameDeckReplacesItsTrackWithTheSameFade()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 2 * Release);
        var flash = await PrepareAsync(PlayerId.DeckA, .25f, 2 * Release);
        Launch(null, first, true);
        studio.SetFixedLaunch(first, flash, Time(50));
        var samples = Pair(Read(60 + Release), PlayerId.DeckA);
        Assert.Equal(.5f, samples[49]);
        Assert.Equal(.75f, samples[50], 3);
        Assert.Equal(.25f, samples[50 + Release]);
    }

    [Fact]
    public async Task TheClockDecidesEvenWhenBlocksAreLateOrTheRequestIsOld()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 2 * Release);
        var flash = await PrepareAsync(PlayerId.DeckB, .25f, 2 * Release);
        Launch(null, first, true);
        studio.SetFixedLaunch(first, flash, Time(100));
        Read(20);
        clock.Frames += 30; // Le pilote a pris du retard sur l'horloge.
        Assert.Equal(50, Array.FindIndex(Pair(Read(60), PlayerId.DeckB), sample => sample != 0));
    }

    [Fact]
    public async Task StartsFromSilenceAndAfterAFinishedTrack()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 10);
        var flash = await PrepareAsync(PlayerId.DeckB, .25f, 50);
        Launch(null, first, true);
        studio.SetFixedLaunch(first, flash, Time(30));
        Assert.Equal(30, Array.FindIndex(Pair(Read(40), PlayerId.DeckB), sample => sample != 0));

        await using var idle = new StudioPlayers(clock);
        var alone = await PrepareAsync(PlayerId.DeckA, .25f, 50, idle);
        idle.SetFixedLaunch(null, alone, TimeSpan.Zero);
        idle.Read(new byte[RoutingMatrix.ChannelCount * sizeof(float)]);
        Assert.True(alone.Started);
    }

    [Fact]
    public async Task ASkippedTrackAlreadyPreparedNeverStarts()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 60);
        var skipped = await PrepareAsync(PlayerId.DeckB, .125f, 60);
        var flash = await PrepareAsync(PlayerId.DeckB, .25f, 40);
        var after = await PrepareAsync(PlayerId.DeckA, .75f, 20);
        var last = await PrepareAsync(PlayerId.DeckB, .0625f, 20);
        studio.SetRundownLaunch(new RundownLaunch(null, first, RundownTransition.Auto, true)
        {
            Following = new RundownLaunch(first, skipped, RundownTransition.Auto, false)
        });
        studio.SetFixedLaunch(first, flash, Time(30));
        Read(120); // L'interface n'a rien republié : le titre préparé se présente à la fin du premier, puis du flash.
        Assert.True(flash.Started);
        Assert.False(skipped.Started);
        Assert.True(studio.Starts.TryRead(out var loggedFirst));
        Assert.Same(first.TrackDisplay, loggedFirst.Display);
        Assert.True(studio.Starts.TryRead(out var loggedFlash));
        Assert.Same(flash.TrackDisplay, loggedFlash.Display);
        Assert.False(studio.Starts.TryRead(out _));

        // La suite repart normalement une fois l'interface à jour, sur deux titres d'affilée.
        studio.SetFixedLaunch(null, null, default);
        studio.SetRundownLaunch(new RundownLaunch(flash, after, RundownTransition.Auto, false)
        {
            Following = new RundownLaunch(after, last, RundownTransition.Auto, false)
        });
        Read(30);
        Assert.True(after.Started);
        Assert.True(last.Started);
    }

    [Fact]
    public async Task APausedTrackHoldsTheStartUntilItResumes()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 200);
        var flash = await PrepareAsync(PlayerId.DeckB, .25f, 50);
        Launch(null, first, true);
        studio.SetFixedLaunch(first, flash, Time(20));
        Read(10);
        Assert.True(studio[PlayerId.DeckA].TryPause());
        Read(30);
        Assert.False(flash.Started);
        Assert.True(studio[PlayerId.DeckA].TryPlay());
        Read(1);
        Assert.True(flash.Started);
    }

    [Fact]
    public async Task AWithdrawnCancelledOrLostStartLeavesTheTrackOnAir()
    {
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 500);
        var flash = await PrepareAsync(PlayerId.DeckB, .25f, 50);
        Launch(null, first, true);
        studio.SetFixedLaunch(first, flash, Time(10));
        studio.SetFixedLaunch(null, null, default);
        Read(20);
        Assert.False(flash.Started);

        studio.SetFixedLaunch(first, flash, Time(10));
        studio.PauseAll(); // Perte de la sortie.
        Assert.True(studio[PlayerId.DeckA].TryPlay());
        Read(20);
        Assert.False(flash.Started);

        studio.SetFixedLaunch(first, flash, Time(10));
        flash.Cancel();
        Assert.All(Pair(Read(20), PlayerId.DeckA), sample => Assert.Equal(.5f, sample));
    }

    [Fact]
    public async Task CuttingDuringACrossfadeNeverRaisesTheTrackAlreadyFading()
    {
        studio.DefaultFades = new(default, default, Time(1000), FadeCurve.Linear);
        var first = await PrepareAsync(PlayerId.DeckA, .5f, 2000);
        var second = await PrepareAsync(PlayerId.DeckB, .25f, 2 * Release);
        studio.DefaultFades = FadeSettings.None;
        var flash = await PrepareAsync(PlayerId.DeckB, .125f, 2 * Release);
        studio.SetRundownLaunch(new RundownLaunch(null, first, RundownTransition.Auto, true)
        {
            Following = new RundownLaunch(first, second, RundownTransition.Fade, false)
        });
        studio.SetFixedLaunch(first, flash, Time(1800)); // Le premier titre est alors à 20 % de son niveau.
        var fading = Pair(Read(2100), PlayerId.DeckA);
        Assert.InRange(fading[1801], .08f, .11f);
        for (int i = 1001; i < fading.Length; i++)
            Assert.True(fading[i] <= fading[i - 1] + 1e-4f, $"remontée à la trame {i}");
    }

    [Fact]
    public async Task DoesNotAllocateInTheCallback()
    {
        var flash = await PrepareAsync(PlayerId.DeckA, .5f, 20);
        var samples = new float[10 * RoutingMatrix.ChannelCount];
        long allocated = await RenderProbe.MeasureAsync(
            () =>
            {
                studio.Read([]);
                studio.SetFixedLaunch(null, flash, Time(5));
            },
            () => studio.Read(MemoryMarshal.AsBytes(samples.AsSpan())));
        Assert.Equal(0, allocated);
        Assert.True(flash.Started);
    }

    private void Launch(RundownAudio? current, RundownAudio next, bool immediate) =>
        studio.SetRundownLaunch(new RundownLaunch(current, next, RundownTransition.Auto, immediate));

    private async Task<RundownAudio> PrepareAsync(PlayerId deck, float level, int frames, StudioPlayers? target = null)
    {
        var path = Path.Combine(folder.FullName, Guid.NewGuid() + ".wav");
        using (var file = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
        {
            float[] samples = [.. Enumerable.Repeat(level, frames * 2)];
            file.WriteSamples(samples, 0, samples.Length);
        }
        return await (target ?? studio).PrepareRundownAsync(deck,
            new MediaItem(1, path, path, null, null, null, null, Time(frames).Ticks, null), new PlaybackDisplay(path), default);
    }

    /// <summary>Un bloc rendu, puis l'horloge avance d'autant.</summary>
    private float[] Read(int frames)
    {
        var output = new float[frames * RoutingMatrix.ChannelCount];
        studio.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        clock.Frames += frames;
        return output;
    }

    private float[] Pair(float[] output, PlayerId deck)
    {
        int channel = studio.Routing[deck] - 1;
        return output.Where((_, i) => i % RoutingMatrix.ChannelCount == channel).ToArray();
    }

    private static TimeSpan Time(int frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate);

    private sealed class FrameClock : TimeProvider
    {
        public long Frames;
        public override long TimestampFrequency => Player.SampleRate;
        public override long GetTimestamp() => Frames;
    }

    public async ValueTask DisposeAsync()
    {
        await studio.DisposeAsync();
        folder.Delete(true);
    }
}

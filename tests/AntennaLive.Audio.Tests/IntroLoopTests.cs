using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Gain de normalisation (MED-10) et boucle d'intro (MED-09), appliqués par le décodeur, jamais au rendu.</summary>
[Collection(nameof(RenderProbe))]
public sealed class IntroLoopTests : IAsyncDisposable
{
    private const float Intro = 0.25f;
    private const float Body = 0.75f;
    private const int IntroFrames = Player.SampleRate * 3 / 2; // 1,5 s
    private const int TrackFrames = Player.SampleRate * 3;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly Player player = new();

    [Fact]
    public async Task GainIsAppliedToEverySampleAndDisabledGivesUnity()
    {
        var path = WriteTrack(TrackFrames, _ => 0.5f);
        await player.PreloadAsync(path, default, loudness: new(-12, -6)); // -6 dB vers -18 LUFS.
        Assert.True(player.TryStartNext());
        Assert.Equal(0.5f * 0.5011872f, FirstSound(), 5);

        player.Loudness = LoudnessSettings.Default with { Enabled = false };
        await player.PreloadAsync(path, default, loudness: new(-12, -6));
        Assert.True(player.TryStartNext());
        Assert.Equal(0.5f, FirstSound(), 5);
    }

    [Fact]
    public async Task CartWallAndCartridgeLoadsAreNormalizedToo()
    {
        var path = WriteTrack(TrackFrames, _ => 0.5f);
        await player.PlayReplacingAsync(path, TimeSpan.Zero, null, false, default, new(-24, -12)); // +6 dB plafonné.
        Assert.Equal(0.5f * 1.9952623f, FirstSound(), 4);
        await player.LoadAsync(path, default, FadeSettings.None, null, new(-18, -1));
        Assert.True(player.TryPlay());
        Assert.Equal(0.5f, FirstSound(), 5);
    }

    [Fact]
    public async Task ManualHoldLoopsTheIntroThenTheTrackContinuesWhenReleased()
    {
        await StartAsync(introLoop: false);
        Assert.True(player.Snapshot.CanLoopIntro);
        player.IntroHold.Manual = true;
        var heard = await PlayAsync(IntroFrames * 2 + Player.SampleRate / 2);
        Assert.DoesNotContain(Body, heard);
        Assert.True(player.Snapshot.Duration > TimeSpan.FromSeconds(3));
        Assert.True(player.Snapshot.Remaining > TimeSpan.FromSeconds(1.5));
        Assert.NotNull(player.Snapshot.IntroRemaining);

        player.IntroHold.Manual = false;
        heard = await PlayAsync(IntroFrames + Player.SampleRate / 2);
        Assert.Contains(Body, heard);
        int body = heard.IndexOf(Body);
        Assert.All(heard[body..], sample => Assert.Equal(Body, sample));
    }

    [Fact]
    public async Task TitleOptionLoopsOnlyWhileTheMicrophoneIsOpen()
    {
        player.IntroHold.MicOpen = true;
        await StartAsync(introLoop: true);
        Assert.True(player.Snapshot.MicLoop);
        Assert.DoesNotContain(Body, await PlayAsync(IntroFrames * 2));
        player.IntroHold.MicOpen = false;
        Assert.Contains(Body, await PlayAsync(IntroFrames + Player.SampleRate / 2));
    }

    [Fact]
    public async Task OpenMicrophoneWithoutTheTitleOptionDoesNotLoop()
    {
        player.IntroHold.MicOpen = true;
        await StartAsync(introLoop: false);
        Assert.Contains(Body, await PlayAsync(IntroFrames + Player.SampleRate / 2));
        Assert.Equal(TimeSpan.FromSeconds(3), player.Snapshot.Duration);
    }

    [Fact]
    public async Task ShortIntroOrPreviewNeverLoops()
    {
        var path = WriteTrack(TrackFrames, frame => frame < Player.SampleRate / 2 ? Intro : Body);
        await player.PreloadAsync(path, default, markers: new(IntroEnd: TimeSpan.FromSeconds(0.5)), introLoop: true);
        Assert.True(player.TryStartNext());
        player.Read([]);
        Assert.False(player.Snapshot.CanLoopIntro);

        await player.PlayPreviewAsync(path, new(IntroEnd: TimeSpan.FromSeconds(2)), PreviewPoint.Start, () => true, default);
        player.Read([]);
        Assert.False(player.Snapshot.CanLoopIntro);
    }

    [Fact]
    public async Task ManualHoldDropsAtTheNextTrack()
    {
        await StartAsync(introLoop: false);
        player.IntroHold.Manual = true;
        await StartAsync(introLoop: false);
        player.Read([]);
        Assert.False(player.IntroHold.Manual);
    }

    [Fact]
    public async Task LoopingAddsNothingToTheRenderThread()
    {
        await StartAsync(introLoop: false);
        player.IntroHold.Manual = true;
        var block = new byte[480 * 8];
        long allocated = await RenderProbe.MeasureAsync(() => player.Read(block), () =>
        {
            for (int i = 0; i < 400; i++)
            {
                player.Read(block);
                Thread.Sleep(2);
            }
        });
        Assert.Equal(0, allocated);
    }

    private async Task StartAsync(bool introLoop)
    {
        var path = WriteTrack(TrackFrames, frame => frame < IntroFrames ? Intro : Body);
        await player.PreloadAsync(path, default, markers: new(IntroEnd: TimeSpan.FromSeconds(1.5)), introLoop: introLoop);
        Assert.True(player.TryStartNext());
        player.Read([]);
    }

    // Lit au rythme d'une carte son, sans compter les blocs vides d'un décodeur en retard.
    private async Task<List<float>> PlayAsync(int frames)
    {
        var heard = new List<float>(frames);
        var block = new float[1200 * 2];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        long start = player.Snapshot.Frames;
        while (player.Snapshot.Frames - start < frames && player.Snapshot.State is PlayerState.Playing or PlayerState.Ending)
        {
            Array.Clear(block);
            player.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            for (int i = 0; i < block.Length; i += 2)
            {
                if (block[i] != 0)
                    heard.Add(block[i]);
            }
            await Task.Delay(5, timeout.Token);
        }
        return heard;
    }

    private float FirstSound()
    {
        var block = new float[64];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!timeout.IsCancellationRequested)
        {
            player.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            if (block[0] != 0)
                return block[0];
            Thread.Sleep(1);
        }
        throw new TimeoutException();
    }

    private string WriteTrack(int frames, Func<int, float> value)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid():N}.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        var samples = new float[frames * 2];
        for (int frame = 0; frame < frames; frame++)
            samples[2 * frame] = samples[2 * frame + 1] = value(frame);
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await player.DisposeAsync();
        directory.Delete(true);
    }
}

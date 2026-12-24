using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Mixage interne (AUD-10) et niveaux (AUD-08).</summary>
[Collection(nameof(RenderProbe))]
public sealed class InternalMixTests : IAsyncDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();

    [Fact]
    public async Task SumsEveryPlayerExceptPreviewWhateverTheRouting()
    {
        Assert.Equal(2, players.MixProgram.WaveFormat.Channels);
        Assert.Equal(48000, players.MixProgram.WaveFormat.SampleRate);
        float expected = 0;
        foreach (var id in Enum.GetValues<PlayerId>())
        {
            float level = id == PlayerId.Preview ? .5f : ((int)id + 1) / 256f;
            await StartAsync(id, level, -level);
            if (id != PlayerId.Preview)
                expected += level;
        }

        // Plus grand que le tampon de travail, et plein de restes : tout doit être réécrit.
        var block = new float[2 * 4097];
        Array.Fill(block, float.NaN);
        Render(block);
        for (int i = 0; i < block.Length; i += 2)
        {
            Assert.Equal(expected, block[i], 6);
            Assert.Equal(-expected, block[i + 1], 6);
        }
        Assert.Equal(4097, players[PlayerId.Cartridge8].Snapshot.Frames);
        Assert.Equal(0, players[PlayerId.Preview].Snapshot.Frames);
    }

    [Fact]
    public async Task OverloadIsLimitedToFullScaleAndReportedBeforeClipping()
    {
        await StartAsync(PlayerId.DeckA, .75f, -.75f);
        await StartAsync(PlayerId.WallA, .5f, -.5f);
        var block = new float[2 * 64];
        Render(block);
        Assert.All(block.Where((_, i) => i % 2 == 0), sample => Assert.Equal(1, sample));
        Assert.All(block.Where((_, i) => i % 2 == 1), sample => Assert.Equal(-1, sample));
        Assert.Equal(new StereoPeak(1.25f, 1.25f), players.ProgramLevels.Take());

        players[PlayerId.WallA].TryStop();
        Render(block);
        Assert.Equal(.75f, block[0]);
        Assert.Equal(new StereoPeak(.75f, .75f), players.ProgramLevels.Take());
    }

    [Fact]
    public async Task EachPlayerReportsItsOwnPeakOnTheConsoleToo()
    {
        await StartAsync(PlayerId.DeckB, .5f, -.25f);
        await StartAsync(PlayerId.Cartridge1, .125f, 0);
        var block = new float[32 * 64];
        players.Read(MemoryMarshal.AsBytes(block.AsSpan()));
        Assert.Equal(new StereoPeak(.5f, .25f), players[PlayerId.DeckB].Levels.Take());
        Assert.Equal(new StereoPeak(.125f, 0), players[PlayerId.Cartridge1].Levels.Take());
        Assert.Equal(default, players[PlayerId.DeckA].Levels.Take());
        Assert.Equal(default, players.ProgramLevels.Take());
    }

    [Fact]
    public async Task PeakIsHeldUntilItIsReadThenReturnsToZeroWhenPaused()
    {
        // Une seule trame forte au début : elle doit survivre aux blocs suivants tant que l'interface n'a pas relevé.
        await StartAsync(PlayerId.DeckA, .125f, .125f, firstFrame: .75f);
        var block = new float[2 * 16];
        for (int i = 0; i < 5; i++)
            Render(block);
        var levels = players[PlayerId.DeckA].Levels;
        Assert.Equal(.75f, levels.Take().Max);
        Assert.Equal(default, levels.Take());
        Render(block);
        Assert.Equal(.125f, levels.Take().Max);
        players[PlayerId.DeckA].TryPause();
        Render(block);
        Assert.Equal(default, levels.Take());
    }

    [Fact]
    public async Task LevelIsMeasuredAfterTheStopFade()
    {
        await StartAsync(PlayerId.WallA, .5f, .5f);
        var block = new float[2 * 480];
        Render(block);
        var levels = players[PlayerId.WallA].Levels;
        levels.Take();
        Assert.True(players[PlayerId.WallA].TryFadeStop(TimeSpan.FromMilliseconds(20)));
        Render(block);
        float before = levels.Take().Max;
        Render(block);
        float after = levels.Take().Max;
        Assert.True(after < before, $"{after} >= {before}");
        Assert.InRange(after, 0.0001f, .5f);
    }

    [Fact]
    public void InvalidSamplesNeverReachTheMeter()
    {
        var meter = new LevelMeter();
        meter.Add([float.NaN, .25f, -.5f, float.NaN]);
        Assert.Equal(new StereoPeak(.5f, .25f), meter.Take());
    }

    [Fact]
    public async Task ReadingWhileRenderingNeverLosesAPeak()
    {
        var meter = new LevelMeter();
        float highest = 0;
        using var done = new CancellationTokenSource();
        var reader = Task.Run(() =>
        {
            while (!done.IsCancellationRequested)
                highest = MathF.Max(highest, meter.Take().Max);
        });
        for (int i = 1; i <= 200_000; i++)
            meter.Add([i / 200_000f, 0]);
        done.Cancel();
        await reader;
        Assert.Equal(1, MathF.Max(highest, meter.Take().Max));
    }

    [Fact]
    public async Task MixingAndMeteringDoNotAllocate()
    {
        players.ResetSilenceMeter(new(Enabled: true));
        await StartAsync(PlayerId.DeckA, .75f, .75f);
        await StartAsync(PlayerId.WallA, .5f, .5f);
        await StartAsync(PlayerId.Cartridge1, .25f, .25f);
        var block = new float[2 * 64];
        long bytes = await RenderProbe.MeasureAsync(() => Render(block), () =>
        {
            for (int i = 0; i < 128; i++)
                Render(block);
        });
        Assert.Equal(0, bytes);
        Assert.Equal(129 * 64, players[PlayerId.Cartridge1].Snapshot.Frames);
    }

    [Fact]
    public async Task ProgrammeSilenceIgnoresPreviewAndUsesTheMixedOutput()
    {
        players.ResetSilenceMeter(new(Enabled: true, Seconds: 1));
        await StartAsync(PlayerId.DeckA, .5f, .5f);
        await StartAsync(PlayerId.Preview, .5f, .5f);
        var block = new float[2 * 480];
        Render(block);
        Assert.Equal(ProgramSilence.Monitoring, players.SilenceMeter!.Read());

        Assert.True(players[PlayerId.DeckA].TryStop());
        for (int i = 0; i < 100; i++)
        {
            Render(block);
            players[PlayerId.Preview].Read(MemoryMarshal.AsBytes(block.AsSpan()));
        }
        Assert.Equal(ProgramSilence.Detected, players.SilenceMeter.Read());
    }

    private async Task StartAsync(PlayerId id, float left, float right, float? firstFrame = null)
    {
        string path = Path.Combine(directory.FullName, $"{id}.wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            float[] samples = new float[24000];
            for (int i = 0; i < samples.Length; i += 2)
            {
                samples[i] = left;
                samples[i + 1] = right;
            }
            samples[0] = firstFrame ?? left;
            writer.WriteSamples(samples, 0, samples.Length);
        }
        await players[id].LoadAsync(path, default);
        Assert.True(players[id].TryPlay());
    }

    private void Render(Span<float> block)
    {
        var bytes = MemoryMarshal.AsBytes(block);
        if (players.MixProgram.Read(bytes) != bytes.Length)
            throw new InvalidOperationException();
    }

    public async ValueTask DisposeAsync()
    {
        await players.DisposeAsync();
        directory.Delete(true);
    }
}

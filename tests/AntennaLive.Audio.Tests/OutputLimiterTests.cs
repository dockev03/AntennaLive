using System.Runtime.InteropServices;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Limiteur de sécurité des sorties (AUD-13).</summary>
[Collection(nameof(RenderProbe))]
public sealed class OutputLimiterTests : IAsyncDisposable
{
    private const int Lookahead = OutputLimiter.LookaheadFrames;
    private static readonly float Ceiling = (float)Math.Pow(10, -1 / 20.0);
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();

    [Fact]
    public void LookaheadIsOneMillisecond()
    {
        Assert.Equal(48, Lookahead);
        Assert.Equal(TimeSpan.FromMilliseconds(1), OutputLimiter.Delay);
    }

    [Theory]
    [InlineData(-1, 100, true)]
    [InlineData(-6, 10, true)]
    [InlineData(0, 1000, true)]
    [InlineData(-6.5, 100, false)]
    [InlineData(0.5, 100, false)]
    [InlineData(-1, 9, false)]
    [InlineData(-1, 1001, false)]
    [InlineData(double.NaN, 100, false)]
    public void SettingsStayWithinTheirRange(double ceiling, int release, bool valid)
    {
        Assert.Equal(valid, new LimiterSettings(true, ceiling, release).IsValid);
        Assert.Equal(new LimiterSettings(true, -1, 100), new LimiterSettings());
    }

    [Fact]
    public void UnconfiguredLimiterLeavesTheOutputUntouchedAndUndelayed()
    {
        var limiter = new OutputLimiter(1, new LimiterReduction());
        float[] block = [1.5f, -2f, .25f, .5f];
        limiter.Process(block, 2);
        Assert.Equal([1.5f, -2f, .25f, .5f], block);
        Assert.Null(limiter.Settings);
    }

    [Fact]
    public void ASignalUnderTheCeilingOnlyComesOutOneMillisecondLater()
    {
        var limiter = Configured(1);
        var input = Sine(4800, .5f);
        var output = (float[])input.Clone();
        limiter.Process(output, 2);
        for (int frame = 0; frame < Lookahead; frame++)
            Assert.Equal(0f, output[2 * frame]);
        for (int frame = Lookahead; frame < input.Length / 2; frame++)
        {
            Assert.Equal(input[2 * (frame - Lookahead)], output[2 * frame]);
            Assert.Equal(input[2 * (frame - Lookahead) + 1], output[2 * frame + 1]);
        }
    }

    [Fact]
    public void APeakSixDecibelsOverFullScaleNeverExceedsTheCeiling()
    {
        var reduction = new LimiterReduction();
        var limiter = Configured(1, reduction: reduction);
        var block = Sine(9600, 2f);
        block[2 * 4000] = 4f; // Crête isolée, d'une seule trame.
        limiter.Process(block, 2);
        Assert.All(block, sample => Assert.True(MathF.Abs(sample) <= Ceiling * 1.000001f, $"{sample} > {Ceiling}"));

        // La crête isolée ressort au plafond, à sa place retardée : réduite, pas écrêtée.
        Assert.Equal(Ceiling, MathF.Abs(block[2 * (4000 + Lookahead)]), 4);
        Assert.InRange(LimiterReduction.ToDecibels(reduction.Take()), 13, 13.1); // 4 → -1 dBFS.
        Assert.Equal(1f, reduction.Take());
    }

    [Fact]
    public void TheGainRampsDownBeforeThePeakInsteadOfJumping()
    {
        var limiter = Configured(1);
        var block = new float[2 * 400];
        Array.Fill(block, .5f);
        for (int frame = 200; frame < 400; frame++)
            block[2 * frame] = block[2 * frame + 1] = 2f;
        limiter.Process(block, 2);

        // La rampe commence une fenêtre avant la crête et descend sans à-coup.
        int peak = 200 + Lookahead;
        float before = block[2 * (peak - Lookahead - 1)];
        Assert.Equal(.5f, before);
        for (int frame = peak - Lookahead; frame < peak; frame++)
            Assert.True(block[2 * frame] <= block[2 * (frame - 1)] + 1e-6f, $"trame {frame}");
        Assert.True(block[2 * (peak - 1)] < .5f);
    }

    [Fact]
    public void BothSidesOfAPairShareTheSameGain()
    {
        var limiter = Configured(1);
        var block = new float[2 * 1000];
        for (int frame = 0; frame < 1000; frame++)
        {
            block[2 * frame] = 2f;
            block[2 * frame + 1] = .25f;
        }
        limiter.Process(block, 2);
        float gain = block[2 * 900] / 2f;
        Assert.Equal(Ceiling / 2f, gain, 4);
        Assert.Equal(.25f * gain, block[2 * 900 + 1], 5);
    }

    [Fact]
    public void ReleaseFollowsItsTimeConstant()
    {
        // Règle de timing : après la dernière crête, le gain comble 63 % de l'écart en une constante de temps.
        var limiter = Configured(1, releaseMs: 100);
        int loud = 4800;
        int release = Player.SampleRate / 10;
        var block = new float[2 * (loud + 3 * release)];
        for (int frame = 0; frame < block.Length / 2; frame++)
            block[2 * frame] = block[2 * frame + 1] = frame < loud ? 2f : .5f;
        limiter.Process(block, 2);

        float Gain(int inputFrame) => block[2 * (inputFrame + Lookahead)] / .5f;
        float reduced = Ceiling / 2f;
        // L'enveloppe met une fenêtre à remonter ; le relâchement part de là.
        int start = loud + Lookahead + 1;
        float expected = 1 - (1 - reduced) * MathF.Exp(-1);
        Assert.InRange(Gain(start + release), expected - .005f, expected + .005f);
        Assert.True(Gain(start + release / 2) < expected);
        float twice = 1 - (1 - reduced) * MathF.Exp(-2);
        Assert.InRange(Gain(start + 2 * release), twice - .005f, twice + .005f);
    }

    [Fact]
    public void DisablingKeepsTheDelaySoSwitchingNeverJumps()
    {
        var limiter = new OutputLimiter(1, new LimiterReduction());
        limiter.Configure(new LimiterSettings(Enabled: false));
        var block = new float[2 * 200];
        for (int frame = 0; frame < 200; frame++)
            block[2 * frame] = block[2 * frame + 1] = frame + 1f;
        limiter.Process(block, 2);
        Assert.Equal(0f, block[2 * (Lookahead - 1)]);
        Assert.Equal(1f, block[2 * Lookahead]);
        Assert.Equal(200f - Lookahead, block[^1]); // Ni gain ni borne quand il est coupé.

        // Réactivé : même retard, la trame suivante sort, déjà ramenée sous le plafond (la détection n'a pas cessé).
        limiter.Configure(new LimiterSettings());
        float[] next = [.25f, .25f];
        limiter.Process(next, 2);
        Assert.InRange(next[0], 0.0001f, Ceiling * 1.000001f);
    }

    [Fact]
    public void ALowerCeilingAppliesFullyAfterTheLookahead()
    {
        var limiter = Configured(1);
        var block = Constant(2000, .8f);
        limiter.Process(block, 2);
        Assert.Equal(.8f, block[^1]);

        limiter.Configure(new LimiterSettings(CeilingDb: -6));
        block = Constant(2000, .8f);
        limiter.Process(block, 2);
        float lowered = (float)Math.Pow(10, -6 / 20.0);
        Assert.All(block.Skip(2 * (2 * Lookahead + 1)), sample => Assert.True(sample <= lowered * 1.000001f));
        Assert.Equal(lowered, block[^1], 4);
    }

    [Fact]
    public void NeighbouringPairsAreLimitedIndependently()
    {
        const int stride = RoutingMatrix.ChannelCount;
        var limiter = Configured(stride / 2);
        var block = new float[stride * 1000];
        for (int frame = 0; frame < 1000; frame++)
        {
            block[frame * stride] = block[frame * stride + 1] = 2f; // Paire 1/2 saturée.
            block[frame * stride + 2] = block[frame * stride + 3] = .5f; // Paire 3/4 sous le plafond.
            block[frame * stride + 30] = block[frame * stride + 31] = -3f; // Paire 31/32 saturée.
        }
        limiter.Process(block, stride);
        int last = 999 * stride;
        Assert.Equal(Ceiling, block[last], 4);
        Assert.Equal(.5f, block[last + 2]);
        Assert.Equal(-Ceiling, block[last + 31], 4);
        Assert.Equal(0f, block[last + 4]);
    }

    [Fact]
    public void ResetForgetsTheDelayedSound()
    {
        var limiter = Configured(1);
        var block = Constant(100, .5f);
        limiter.Process(block, 2);
        limiter.Reset();
        var next = new float[2 * Lookahead];
        limiter.Process(next, 2);
        Assert.All(next, sample => Assert.Equal(0f, sample));
    }

    [Fact]
    public void ReadingWhileRenderingNeverLosesTheDeepestReduction()
    {
        var reduction = new LimiterReduction();
        reduction.Add(.5f);
        reduction.Add(.75f);
        Assert.Equal(.5f, reduction.Take());
        Assert.Equal(1f, reduction.Take());
        Assert.Equal(0, LimiterReduction.ToDecibels(1f));
        Assert.Equal(6.02, LimiterReduction.ToDecibels(.5f), 2);
    }

    [Fact]
    public async Task TheInternalMixIsLimitedAfterItsLevelIsMeasured()
    {
        players.ConfigureLimiter(new LimiterSettings());
        await StartAsync(PlayerId.DeckA, .75f);
        await StartAsync(PlayerId.WallA, .5f);
        var block = new float[2 * 4800];
        Render(block);
        Assert.Equal(0f, block[0]); // Retard d'anticipation.
        Assert.All(block, sample => Assert.True(MathF.Abs(sample) <= Ceiling * 1.000001f));
        Assert.Equal(Ceiling, block[^2], 4);
        Assert.Equal(new StereoPeak(1.25f, 1.25f), players.ProgramLevels.Take()); // SAT garde son sens.
        Assert.True(LimiterReduction.ToDecibels(players.LimiterReduction.Take()) > 2.9);
        Assert.Equal(OutputLimiter.Delay, players.LimiterDelay);
    }

    [Fact]
    public async Task EachConsolePairIsLimitedOnItsOwn()
    {
        const int stride = RoutingMatrix.ChannelCount;
        players.ConfigureLimiter(new LimiterSettings());
        var routes = RoutingMatrix.Default.ToArray();
        await StartAsync(PlayerId.WallA, 1.5f); // Un son déjà trop fort sur sa paire.
        await StartAsync(PlayerId.DeckA, .5f);
        var block = new float[stride * 4800];
        players.Read(MemoryMarshal.AsBytes(block.AsSpan()));
        int last = 4799 * stride;
        Assert.Equal(Ceiling, block[last + routes[(int)PlayerId.WallA] - 1], 4);
        Assert.Equal(.5f, block[last + routes[(int)PlayerId.DeckA] - 1]);
    }

    [Fact]
    public async Task LimitingAllocatesNothingNotEvenOnTheFirstBlock()
    {
        await StartAsync(PlayerId.DeckA, .75f);
        await StartAsync(PlayerId.WallA, .75f);
        var mix = new float[2 * 64];
        var console = new float[RoutingMatrix.ChannelCount * 64];
        long bytes = await RenderProbe.MeasureAsync(() => players.ConfigureLimiter(new LimiterSettings()), () =>
        {
            for (int i = 0; i < 1000; i++)
            {
                Render(mix);
                players.Read(MemoryMarshal.AsBytes(console.AsSpan()));
            }
        });
        Assert.Equal(0, bytes);
        Assert.True(players.LimiterReduction.Take() < 1f);
    }

    [Fact]
    public async Task PausingTheOutputsClearsTheDelayedSound()
    {
        players.ConfigureLimiter(new LimiterSettings());
        await StartAsync(PlayerId.DeckA, .5f);
        var block = new float[2 * 480];
        Render(block);
        players.PauseAll();
        var next = new float[2 * Lookahead];
        Render(next);
        Assert.All(next, sample => Assert.Equal(0f, sample));
    }

    private static OutputLimiter Configured(int pairs, int releaseMs = 100, LimiterReduction? reduction = null)
    {
        var limiter = new OutputLimiter(pairs, reduction ?? new LimiterReduction());
        limiter.Configure(new LimiterSettings(ReleaseMs: releaseMs));
        return limiter;
    }

    private static float[] Sine(int frames, float amplitude)
    {
        var block = new float[2 * frames];
        for (int frame = 0; frame < frames; frame++)
            block[2 * frame] = block[2 * frame + 1] = amplitude * MathF.Sin(2 * MathF.PI * 440 * frame / Player.SampleRate);
        return block;
    }

    private static float[] Constant(int frames, float level)
    {
        var block = new float[2 * frames];
        Array.Fill(block, level);
        return block;
    }

    private async Task StartAsync(PlayerId id, float level)
    {
        string path = Path.Combine(directory.FullName, $"{id}.wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            float[] samples = new float[96000];
            Array.Fill(samples, level);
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

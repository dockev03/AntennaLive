using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

// Traitement par catégorie (AUD-14) et atténuation par jingle (CW-13).
[Collection(nameof(RenderProbe))]
public sealed class ProcessingAndDuckTests : IAsyncDisposable
{
    private const int Chunk = 2400; // 50 ms
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private readonly Player player = new();

    private static readonly ProcessingParameters CompressorOnly = new(0, 0, 3000, -20, 3, 5, 150);

    // 0,5 = -6,02 dBFS : 13,98 dB au-dessus du seuil de -20, réduits des deux tiers par un taux de 3.
    private static readonly float LoudReductionDb = (20 * MathF.Log10(.5f) + 20) * 2 / 3;

    // ---- Réglages et résolution par catégorie ----

    [Fact]
    public void DefaultProfilesAreValidAndOnlyTheActiveOnesAreApplied()
    {
        var settings = ProcessingSettings.Default;
        Assert.True(settings.IsValid);
        Assert.Same(settings.Voice, settings.For(ProcessingProfile.Voice));
        Assert.Same(settings.Music, settings.For(ProcessingProfile.Music));
        Assert.Same(settings.Advert, settings.For(ProcessingProfile.Advert));
        Assert.Null(settings.For(ProcessingProfile.None));
        Assert.Null((settings with { Enabled = false }).For(ProcessingProfile.Voice));
        Assert.Null((settings with { Voice = new(0, 0, 3000, -20, 1, 5, 150) }).For(ProcessingProfile.Voice));
    }

    [Theory]
    [InlineData(10, 0, 3000, -20, 3, 5, 150)]
    [InlineData(0, 7, 3000, -20, 3, 5, 150)]
    [InlineData(0, 0, 500, -20, 3, 5, 150)]
    [InlineData(0, 0, 3000, -41, 3, 5, 150)]
    [InlineData(0, 0, 3000, -20, .5, 5, 150)]
    [InlineData(0, 0, 3000, -20, 9, 5, 150)]
    [InlineData(0, 0, 3000, -20, 3, 0, 150)]
    [InlineData(0, 0, 3000, -20, 3, 5, 10)]
    public void OutOfRangeParametersAreRejected(double hp, double presence, double hz, double threshold, double ratio,
        int attack, int release) =>
        Assert.False(new ProcessingParameters(hp, presence, hz, threshold, ratio, attack, release).IsValid);

    [Fact]
    public void ASubcategoryInheritsItsParentProfileUnlessItHasItsOwn()
    {
        CategoryProcessingRow[] rows =
        [
            new(1, null, ProcessingProfile.Music),
            new(2, 1, null),
            new(3, 1, ProcessingProfile.Voice),
            new(4, null, null),
            new(5, 4, null)
        ];
        Assert.Equal(ProcessingProfile.Music, CategoryProcessing.Resolve(rows, 1));
        Assert.Equal(ProcessingProfile.Music, CategoryProcessing.Resolve(rows, 2));
        Assert.Equal(ProcessingProfile.Voice, CategoryProcessing.Resolve(rows, 3));
        Assert.Equal(ProcessingProfile.None, CategoryProcessing.Resolve(rows, 5));
        Assert.Equal(ProcessingProfile.None, CategoryProcessing.Resolve(rows, 99));
        Assert.Equal(ProcessingProfile.None, CategoryProcessing.Resolve(rows, null));
    }

    [Fact]
    public void ALoopOfParentsEndsWithoutAProfile()
    {
        CategoryProcessingRow[] rows = [new(1, 2, null), new(2, 1, null)];
        Assert.Equal(ProcessingProfile.None, CategoryProcessing.Resolve(rows, 1));
    }

    [Fact]
    public void DuckDepthIsBounded()
    {
        Assert.True(DuckSettings.Default.IsValid);
        Assert.Equal(-12, DuckSettings.Default.DepthDb);
        Assert.False(new DuckSettings(-25).IsValid);
        Assert.False(new DuckSettings(-2).IsValid);
        Assert.Equal(.2512f, DuckSettings.Default.Gain, 3);
    }

    // ---- Filtres et compresseur ----

    [Fact]
    public void TheHighPassRemovesRumbleAndKeepsTheVoice()
    {
        var parameters = new ProcessingParameters(80, 0, 3000, 0, 1, 5, 150);
        Assert.True(Rms(Sine(30), parameters) < .25 * Rms(Sine(30), null));
        Assert.InRange(Rms(Sine(1000), parameters) / Rms(Sine(1000), null), .98, 1.02);
    }

    [Fact]
    public void ThePresenceLiftsItsFrequencyOnly()
    {
        var parameters = new ProcessingParameters(0, 6, 3000, 0, 1, 5, 150);
        Assert.InRange(Rms(Sine(3000), parameters) / Rms(Sine(3000), null), 1.9, 2.1); // +6 dB
        Assert.InRange(Rms(Sine(100), parameters) / Rms(Sine(100), null), .98, 1.05);
    }

    [Fact]
    public void TheCompressorLowersALoudSignalByItsRatioAndLeavesAQuietOneAlone()
    {
        // Une fois l'attaque passée, la réduction est celle du taux.
        var loud = Constant(.5f, Player.SampleRate / 2);
        var processor = new TrackProcessor(CompressorOnly);
        processor.Process(loud);
        Assert.Equal(LoudReductionDb, processor.ReductionDb, 2);
        Assert.Equal(.5f * MathF.Pow(10, -LoudReductionDb / 20), loud[^2], 3);
        Assert.Equal(loud[^2], loud[^1]);

        var quiet = Constant(.05f, Player.SampleRate / 2); // -26 dBFS, sous le seuil
        processor = new TrackProcessor(CompressorOnly);
        processor.Process(quiet);
        Assert.All(quiet, sample => Assert.Equal(.05f, sample));
    }

    [Fact]
    public void TheCompressorReleasesWhenTheSignalDrops()
    {
        var processor = new TrackProcessor(CompressorOnly);
        processor.Process(Constant(.5f, Player.SampleRate / 2));
        processor.Process(Constant(.01f, Player.SampleRate)); // 1 s, soit plus de six constantes de relâchement
        Assert.True(processor.ReductionDb < .03f);
    }

    // ---- Lecteurs ----

    [Fact]
    public async Task AMediaIsProcessedWithTheProfileOfItsCategory()
    {
        player.ProcessingSource = new FakeSource(_ => CompressorOnly);
        await player.PlayReplacingAsync(WriteConstant(.5f, 48_000), TimeSpan.Zero, Display(7), false, default);
        var output = RenderPlayer(9_600);
        Assert.Equal(.5f * MathF.Pow(10, -LoudReductionDb / 20), output[^2], 3);
    }

    [Fact]
    public async Task AFileOutsideTheLibraryOrAFailingSourcePlaysUntouched()
    {
        player.ProcessingSource = new FakeSource(_ => CompressorOnly);
        await player.PlayReplacingAsync(WriteConstant(.5f, 48_000), TimeSpan.Zero, null, false, default);
        Assert.Equal(.5f, RenderPlayer(9_600)[^2], 4);

        player.ProcessingSource = new FakeSource(_ => throw new InvalidOperationException("base absente"));
        await player.PlayReplacingAsync(WriteConstant(.5f, 48_000), TimeSpan.Zero, Display(7), false, default);
        Assert.Equal(.5f, RenderPlayer(9_600)[^2], 4);
    }

    // ---- Atténuation par jingle (CW-13) ----

    [Fact]
    public async Task ADuckingPadLowersTheDecksAndCartridgesThenReleasesThem()
    {
        await StartAsync(PlayerId.DeckA, .5f);
        await StartAsync(PlayerId.Cartridge1, .4f);
        await players[PlayerId.WallA].PlayReplacingAsync(WriteConstant(.1f, 2_400), TimeSpan.Zero, null, true, default,
            ducks: true);

        var block = await RenderAsync(3); // 150 ms, attaque de 100 ms passée
        float floor = DuckSettings.Default.Gain;
        Assert.Equal(.5f * floor, Sample(block, PlayerId.DeckA), 3);
        Assert.Equal(.4f * floor, Sample(block, PlayerId.Cartridge1), 3);
        Assert.Equal(.1f, Sample(block, PlayerId.WallA), 4);

        Assert.True(players[PlayerId.WallA].TryStop());
        block = await RenderAsync(6); // 300 ms : à mi-relâchement
        Assert.InRange(Sample(block, PlayerId.DeckA), .5f * floor + .01f, .49f);
        block = await RenderAsync(8); // 700 ms en tout : relâchement de 600 ms passé
        Assert.Equal(.5f, Sample(block, PlayerId.DeckA), 4);
        Assert.Equal(1f, players.DuckGain(PlayerId.DeckA));
    }

    [Fact]
    public async Task OnlyDuckingPadsLowerAndNeverTheWallOrThePreview()
    {
        await StartAsync(PlayerId.DeckB, .5f);
        await StartAsync(PlayerId.Preview, .3f);
        await players[PlayerId.WallB].PlayReplacingAsync(WriteConstant(.2f, 2_400), TimeSpan.Zero, null, true, default);
        var block = await RenderAsync(3);
        Assert.Equal(.5f, Sample(block, PlayerId.DeckB), 4);

        await players[PlayerId.WallC].PlayReplacingAsync(WriteConstant(.1f, 2_400), TimeSpan.Zero, null, true, default,
            ducks: true);
        block = await RenderAsync(3);
        Assert.Equal(.5f * DuckSettings.Default.Gain, Sample(block, PlayerId.DeckB), 3);
        Assert.Equal(.2f, Sample(block, PlayerId.WallB), 4);
        Assert.Equal(.3f, Sample(block, PlayerId.Preview), 4);
    }

    [Fact]
    public async Task TheDepthSettingIsTakenAtTheNextBlock()
    {
        players.Duck = new DuckSettings(-6);
        await StartAsync(PlayerId.DeckA, .5f);
        await players[PlayerId.WallD].PlayReplacingAsync(WriteConstant(.1f, 2_400), TimeSpan.Zero, null, true, default,
            ducks: true);
        var block = await RenderAsync(3);
        Assert.Equal(.5f * MathF.Pow(10, -6f / 20), Sample(block, PlayerId.DeckA), 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => players.Duck = new DuckSettings(-30));
    }

    [Fact]
    public async Task DuckingDoesNotAllocateInTheRenderCallback()
    {
        await StartAsync(PlayerId.DeckA, .5f);
        await players[PlayerId.WallA].PlayReplacingAsync(WriteConstant(.1f, 2_400), TimeSpan.Zero, null, true, default,
            ducks: true);
        var block = new float[RoutingMatrix.ChannelCount * 64];
        long allocated = await RenderProbe.MeasureAsync(() => Render(block), () =>
        {
            for (int i = 0; i < 100; i++)
                Render(block);
            players[PlayerId.WallA].TryStop();
            for (int i = 0; i < 100; i++)
                Render(block);
        });
        Assert.Equal(0, allocated);
    }

    // ---- Outils ----

    private static PlaybackDisplay Display(long mediaId) => new("Titre") { MediaId = mediaId };

    private sealed class FakeSource(Func<long, ProcessingParameters?> resolve) : ITrackProcessingSource
    {
        public ValueTask<ProcessingParameters?> ResolveAsync(long mediaId, CancellationToken token) =>
            ValueTask.FromResult(resolve(mediaId));
    }

    private static float[] Constant(float value, int frames)
    {
        var samples = new float[2 * frames];
        Array.Fill(samples, value);
        return samples;
    }

    private static float[] Sine(double hz)
    {
        var samples = new float[2 * Player.SampleRate];
        for (int frame = 0; frame < Player.SampleRate; frame++)
            samples[2 * frame] = samples[2 * frame + 1] = .5f * (float)Math.Sin(2 * Math.PI * hz * frame / Player.SampleRate);
        return samples;
    }

    // Seconde moitié seulement : le régime établi, sans la réponse au démarrage des filtres.
    private static double Rms(float[] samples, ProcessingParameters? parameters)
    {
        if (parameters is not null)
            new TrackProcessor(parameters).Process(samples);
        var settled = samples.AsSpan(samples.Length / 2);
        double sum = 0;
        foreach (float sample in settled)
            sum += sample * sample;
        return Math.Sqrt(sum / settled.Length);
    }

    private float[] RenderPlayer(int frames)
    {
        var output = new float[2 * frames];
        player.Read(MemoryMarshal.AsBytes(output.AsSpan()));
        return output;
    }

    private async Task StartAsync(PlayerId id, float value)
    {
        await players[id].LoadAsync(WriteConstant(value, 3 * Player.SampleRate), default);
        Assert.True(players[id].TryPlay());
    }

    // Par tranches de 50 ms, en laissant le décodeur remplir son tampon d'une demi-seconde. Rend la dernière tranche.
    private async Task<float[]> RenderAsync(int chunks)
    {
        var block = new float[RoutingMatrix.ChannelCount * Chunk];
        for (int i = 0; i < chunks; i++)
        {
            Render(block);
            await Task.Delay(15);
        }
        return block;
    }

    private void Render(float[] block) => players.Read(MemoryMarshal.AsBytes(block.AsSpan()));

    // Voie gauche du lecteur, sur la dernière trame de la tranche.
    private float Sample(float[] block, PlayerId id) =>
        block[block.Length - RoutingMatrix.ChannelCount + players.Routing[id] - 1];

    private string WriteConstant(float value, int frames)
    {
        var path = Path.Combine(directory.FullName, $"{Guid.NewGuid()}.wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        var samples = Constant(value, frames);
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        await players.DisposeAsync();
        await player.DisposeAsync();
        directory.Delete(true);
    }
}

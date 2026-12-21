using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>
/// AUD-18 : enchaînement calé sur le temps dans le moteur, avec des titres faits de clics. Plusieurs secondes de rendu :
/// dans la collection non parallélisée du varispeed (ADR-71).
/// </summary>
[Collection(nameof(VarispeedTests))]
public sealed class BeatMixPlaybackTests : IAsyncDisposable
{
    private const int Rate = Player.SampleRate;
    private const double TempoA = 240;
    private const double TempoB = 230;
    private const double Ratio = TempoA / TempoB;

    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers studio = new();

    public BeatMixPlaybackTests()
    {
        studio.DefaultFades = new(default, default, TimeSpan.FromSeconds(1), FadeCurve.Linear);
        studio.BeatMix = new BeatMixSettings(true, 0.06, 0.02);
        // Phase mesurée à 2 trames près : sans master tempo (AUD-19), dont la précision a son propre test.
        studio[PlayerId.DeckB].MasterTempoByDefault = false;
    }

    [Fact]
    public async Task TheFirstDownbeatOfTheNextLandsOnABeatAndStaysInPhaseDuringTheFade()
    {
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        var (a, b) = ReadDecks((int)(5.5 * Rate));
        Assert.Equal(Ratio, studio[PlayerId.DeckB].Snapshot.Speed, 9); // Tenue pendant le fondu.
        var (a2, b2) = ReadDecks(Rate / 2);
        a = [.. a, .. a2];
        b = [.. b, .. b2];

        Assert.Equal(BeatMixOutcome.Matched, next.BeatMixOutcome);
        Assert.NotNull(next.BeatMixStart);
        // Fondu classique à 5 s ; le premier temps de mesure de B (0,1 s après son début) tombe sur le temps de A à 5 s.
        foreach (double beat in new[] { 5.0, 5.25, 5.5, 5.75 })
        {
            int clickA = Peak(a, beat);
            Assert.InRange(clickA, (int)(beat * Rate) - 1, (int)(beat * Rate) + 1);
            Assert.InRange(Peak(b, beat), clickA - 2, clickA + 2);
        }
        Assert.Equal(0, studio[PlayerId.DeckA].Snapshot.Underruns);
        Assert.Equal(0, studio[PlayerId.DeckB].Snapshot.Underruns);
    }

    [Fact]
    public async Task WithMasterTempoTheNextStaysInPhaseWithinAFewMilliseconds()
    {
        studio[PlayerId.DeckB].MasterTempoByDefault = true;
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        var (a, b) = ReadDecks(6 * Rate);

        Assert.Equal(BeatMixOutcome.Matched, next.BeatMixOutcome);
        Assert.True(studio[PlayerId.DeckB].Snapshot.MasterTempo);
        // Les grains du WSOLA déplacent un clic de quelques millisecondes au plus, sans dérive.
        foreach (double beat in new[] { 5.0, 5.25, 5.5, 5.75 })
            Assert.InRange(Peak(b, beat) - Peak(a, beat), -Rate * 6 / 1000, Rate * 6 / 1000);
        Assert.Equal(0, studio[PlayerId.DeckB].Snapshot.Underruns);
    }

    [Fact]
    public async Task TheBassSwapRunsOnBothDecksDuringTheMatchedFadeOnly()
    {
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        ReadDecks((int)(5.2 * Rate));
        Assert.True(studio[PlayerId.DeckA].BassSwapActive);
        Assert.True(studio[PlayerId.DeckB].BassSwapActive);
        ReadDecks(Rate); // Fondu fini vers 5,9 s, puis 20 ms de retour au son direct.
        Assert.False(studio[PlayerId.DeckB].BassSwapActive);
    }

    [Fact]
    public async Task WithoutBassSwapNoFilterRuns()
    {
        studio.BeatMix = new BeatMixSettings(true, 0.06, 0.02, bassSwap: false);
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        ReadDecks((int)(5.2 * Rate));
        Assert.Equal(BeatMixOutcome.Matched, next.BeatMixOutcome);
        Assert.False(studio[PlayerId.DeckA].BassSwapActive);
        Assert.False(studio[PlayerId.DeckB].BassSwapActive);
    }

    [Fact]
    public async Task AfterTheFadeTheNextReturnsToItsOriginalTempo()
    {
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        ReadDecks((int)(6.5 * Rate));
        // Fondu fini vers 5,9 s, puis 2 % par seconde.
        Assert.InRange(studio[PlayerId.DeckB].Snapshot.Speed, 1.025, 1.04);
        ReadDecks(3 * Rate);
        Assert.Equal(1, studio[PlayerId.DeckB].Snapshot.Speed);
    }

    [Fact]
    public async Task AGestureOnTheSpeedTakesOverTheReturn()
    {
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        ReadDecks((int)(5.2 * Rate));
        studio[PlayerId.DeckB].Speed = 1.03;
        ReadDecks(4 * Rate);
        Assert.Equal(1.03, studio[PlayerId.DeckB].Snapshot.Speed);
    }

    [Fact]
    public async Task AnUnreliableGridFallsBackToTheClassicFade()
    {
        var (first, next) = await PrepareAsync(reliable: false);
        Start(first, next);
        var (_, b) = ReadDecks(6 * Rate);
        Assert.Equal(BeatMixOutcome.Unreliable, next.BeatMixOutcome);
        Assert.Null(next.BeatMixStart);
        Assert.InRange(Peak(b, 5.1), (int)(5.1 * Rate) - 1, (int)(5.1 * Rate) + 1);
        Assert.Equal(1, studio[PlayerId.DeckB].Snapshot.Speed);
    }

    [Fact]
    public async Task TheMatchedStartDoesNotAllocateInTheCallback()
    {
        var (first, next) = await PrepareAsync(reliable: true);
        Start(first, next);
        ReadDecks((int)(4.8 * Rate));
        var samples = new float[480 * RoutingMatrix.ChannelCount];
        long allocated = await RenderProbe.MeasureAsync(
            () => studio.Read([]),
            () =>
            {
                for (int i = 0; i < 40; i++)
                    studio.Read(MemoryMarshal.AsBytes(samples.AsSpan()));
            });
        Assert.Equal(0, allocated);
        Assert.True(next.Started);
    }

    // Plus forte crête de la voie autour de l'instant donné (l'interpolation étale un clic sur quelques trames).
    private static int Peak(float[] samples, double seconds)
    {
        int center = (int)(seconds * Rate);
        int best = center - 200;
        for (int i = center - 200; i <= center + 200; i++)
        {
            if (Math.Abs(samples[i]) > Math.Abs(samples[best]))
                best = i;
        }
        return best;
    }

    private void Start(RundownAudio first, RundownAudio next) =>
        studio.SetRundownLaunch(new RundownLaunch(null, first, RundownTransition.Auto, true)
        {
            Following = new RundownLaunch(first, next, RundownTransition.Fade, false)
        });

    private async Task<(RundownAudio First, RundownAudio Next)> PrepareAsync(bool reliable)
    {
        var first = await PrepareAsync(PlayerId.DeckA, TempoA, 0, 6, 1f, 1);
        var next = await PrepareAsync(PlayerId.DeckB, TempoB, 0.1, 10, .5f, reliable ? 1 : 0.5);
        return (first, next);
    }

    private async Task<RundownAudio> PrepareAsync(PlayerId deck, double bpm, double anchor, double seconds, float level,
        double confidence)
    {
        var path = Path.Combine(folder.FullName, Guid.NewGuid() + ".wav");
        int frames = (int)(seconds * Rate);
        var clicks = new HashSet<int>();
        for (double t = anchor; t < seconds; t += 60 / bpm)
            clicks.Add((int)Math.Round(t * Rate));
        using (var file = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2)))
        {
            for (int i = 0; i < frames; i++)
            {
                file.WriteSample(clicks.Contains(i) ? level : 0);
                file.WriteSample(0);
            }
        }
        var duration = TimeSpan.FromSeconds(seconds);
        return await studio.PrepareRundownAsync(deck,
            new MediaItem(1, path, path, null, null, null, null, duration.Ticks, null)
            {
                DetectedGrid = new BeatGrid(bpm, TimeSpan.FromSeconds(anchor)),
                GridConfidence = confidence
            },
            new PlaybackDisplay(path), CancellationToken.None);
    }

    // Par petits blocs, comme le rendu, au plus cinq fois plus vite que le temps réel.
    private (float[] A, float[] B) ReadDecks(int frames)
    {
        var a = new float[frames];
        var b = new float[frames];
        var output = new float[480 * RoutingMatrix.ChannelCount];
        int channelA = studio.Routing[PlayerId.DeckA] - 1;
        int channelB = studio.Routing[PlayerId.DeckB] - 1;
        for (int done = 0; done < frames; done += 480)
        {
            int count = Math.Min(480, frames - done);
            var block = output.AsSpan(0, count * RoutingMatrix.ChannelCount);
            studio.Read(MemoryMarshal.AsBytes(block));
            for (int i = 0; i < count; i++)
            {
                a[done + i] = block[i * RoutingMatrix.ChannelCount + channelA];
                b[done + i] = block[i * RoutingMatrix.ChannelCount + channelB];
            }
            Thread.Sleep(2); // Le tampon du décodeur tient 0,5 s : lui laisser le temps de suivre.
        }
        return (a, b);
    }

    public async ValueTask DisposeAsync()
    {
        await studio.DisposeAsync();
        folder.Delete(true);
    }
}

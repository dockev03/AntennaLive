using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class WaveformTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);

    private static WaveformPeaks Fine(int bins, int spikeAt = -1, sbyte spike = 100)
    {
        var min = new sbyte[bins];
        var max = new sbyte[bins];
        if (spikeAt >= 0)
        {
            max[spikeAt] = spike;
            min[spikeAt] = (sbyte)-spike;
        }
        return new(min, max, WaveformPeaks.FineBin);
    }

    [Fact]
    public void ColumnsAtBinSizeReturnEachBinAndOutsideTheFileIsZero()
    {
        var peaks = Fine(10, spikeAt: 3);
        var min = new sbyte[12];
        var max = new sbyte[12];
        peaks.Columns(Ms(-1), Ms(1), min, max);
        Assert.Equal(0, max[0]); // avant le début
        Assert.Equal(100, max[1 + 3]);
        Assert.Equal(-100, min[1 + 3]);
        Assert.Equal(0, max[1 + 10]); // après la fin
        Assert.Equal(0, max[11]);
    }

    [Fact]
    public void ZoomedOutColumnsKeepTheTallestPeakWhateverThePyramidLevel()
    {
        // 60 000 cases : plusieurs niveaux de pyramide. Une crête isolée doit survivre à tous les zooms.
        var peaks = Fine(60_000, spikeAt: 41_234, spike: 90);
        foreach (int perColumn in new[] { 1, 3, 16, 100, 1_000, 60_000 })
        {
            int columns = (60_000 + perColumn - 1) / perColumn;
            var min = new sbyte[columns];
            var max = new sbyte[columns];
            peaks.Columns(TimeSpan.Zero, Ms(perColumn), min, max);
            Assert.Equal(90, max.Max());
            Assert.Equal(-90, min.Min());
            Assert.Equal(41_234 / perColumn, Array.IndexOf(max, (sbyte)90));
        }
    }

    [Fact]
    public void StoredWaveformIsDrawnAroundTheAxisWithItsCoarseBin()
    {
        var peaks = WaveformPeaks.FromStored([0, 255, 128]);
        Assert.Equal(WaveformPeaks.StoredBin, peaks.Bin);
        Assert.Equal(Ms(300), peaks.Duration);
        var min = new sbyte[3];
        var max = new sbyte[3];
        peaks.Columns(TimeSpan.Zero, Ms(100), min, max);
        Assert.Equal(new sbyte[] { 0, 127, 64 }, max);
        Assert.Equal(new sbyte[] { 0, -127, -64 }, min);
        Assert.Throws<ArgumentException>(() => new WaveformPeaks(new sbyte[2], new sbyte[3], Ms(1)));
    }

    [Fact]
    public void FitShowsTheWholeFileAndTimeMapsBothWays()
    {
        var view = new WaveformViewport(TimeSpan.FromSeconds(100), 1000);
        Assert.True(view.IsFitted);
        Assert.Equal(Ms(100), view.PerPixel);
        Assert.Equal(TimeSpan.FromSeconds(50), view.TimeAt(500));
        Assert.Equal(500, view.XAt(TimeSpan.FromSeconds(50)), 6);
        Assert.Equal(TimeSpan.FromSeconds(100), view.TimeAt(5000)); // hors fenêtre : borné au fichier
    }

    [Fact]
    public void ZoomKeepsTheTimeUnderThePointerAndStaysWithinLimits()
    {
        var view = new WaveformViewport(TimeSpan.FromSeconds(100), 1000);
        var anchor = view.TimeAt(250);
        view.ZoomAt(250, 4);
        Assert.InRange((view.TimeAt(250) - anchor).Duration(), TimeSpan.Zero, Ms(1));
        Assert.Equal(Ms(25), view.PerPixel);

        view.ZoomAt(250, 1_000_000);
        Assert.Equal(WaveformViewport.MinPerPixel, view.PerPixel); // une milliseconde par pixel au plus

        view.ZoomAt(250, 1e-9);
        Assert.True(view.IsFitted);
        Assert.Equal(TimeSpan.Zero, view.Start);
        view.ZoomAt(0, double.NaN);
        Assert.True(view.IsFitted);
    }

    [Fact]
    public void PanAndRevealNeverLeaveTheFile()
    {
        var view = new WaveformViewport(TimeSpan.FromSeconds(100), 1000);
        view.ZoomAt(0, 10); // 10 s visibles
        view.Pan(-500);
        Assert.Equal(TimeSpan.Zero, view.Start);
        view.Pan(1_000_000);
        Assert.Equal(TimeSpan.FromSeconds(90), view.Start);
        view.Reveal(TimeSpan.FromSeconds(20));
        Assert.True(view.XAt(TimeSpan.FromSeconds(20)) is >= 0 and <= 1000);
        view.Resize(500);
        Assert.Equal(500, view.Width);
        Assert.True(view.Start + view.Visible <= view.Duration + Ms(1));
    }

    [Fact]
    public void SnapTakesTheNearestCandidateWithinTolerance()
    {
        var view = new WaveformViewport(TimeSpan.FromSeconds(100), 1000); // 100 ms par pixel
        var candidates = new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10.4) };
        Assert.Equal(TimeSpan.FromSeconds(10), view.Snap(Ms(10_150), candidates, 3));
        Assert.Equal(TimeSpan.FromSeconds(10.4), view.Snap(Ms(10_320), candidates, 3));
        Assert.Equal(Ms(12_000), view.Snap(Ms(12_000), candidates, 3));
    }

    [Fact]
    public async Task ReaderMeasuresOnePeakPerMillisecondAndKeepsTheAnalysisDuration()
    {
        string path = Path.Combine(directory.FullName, "burst.wav");
        using (var writer = new NAudio.Wave.WaveFileWriter(path, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            for (int i = 0; i < 48000; i++)
            {
                // Deux canaux différents : la crête est celle des deux. Un trou de 500 ms à 0,25 s.
                float left = i is >= 12000 and < 12048 ? 0.5f : 0;
                float right = i is >= 12048 and < 12096 ? -0.25f : 0;
                writer.WriteSample(left);
                writer.WriteSample(right);
            }
        }

        var peaks = await WaveformReader.ReadAsync(path, default);
        var analysis = await AudioAnalyzer.AnalyzeAsync(path, default);
        Assert.Equal(1000, peaks.Length);
        Assert.Equal(TimeSpan.FromTicks(analysis.DurationTicks), peaks.Duration);
        var min = new sbyte[1000];
        var max = new sbyte[1000];
        peaks.Columns(TimeSpan.Zero, WaveformPeaks.FineBin, min, max);
        Assert.Equal(64, max[250]);   // 0,5 × 127, arrondi
        Assert.Equal(0, min[250]);
        Assert.Equal(-32, min[251]);  // -0,25 × 127, arrondi
        Assert.Equal(0, max[251]);
        Assert.Equal(2, max.Count(value => value != 0) + min.Count(value => value != 0));
    }

    [Fact]
    public async Task ReaderRejectsEmptyAndCancelledReads()
    {
        string path = Path.Combine(directory.FullName, "empty.wav");
        using (new NAudio.Wave.WaveFileWriter(path, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 1))) { }
        await Assert.ThrowsAsync<InvalidDataException>(() => WaveformReader.ReadAsync(path, default));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WaveformReader.ReadAsync(path, cancelled.Token));
    }

    [Fact]
    public void DeckPlayheadStartsAtTheCueInAndStaysInsideTheIntroLoop()
    {
        var item = new MediaItem(1, "a.wav", "A", null, null, null, null, TimeSpan.FromSeconds(60).Ticks, null)
        {
            Markers = new(CueIn: TimeSpan.FromSeconds(2), IntroEnd: TimeSpan.FromSeconds(6), CueOut: TimeSpan.FromSeconds(50))
        };
        PlayerSnapshot At(double seconds, TimeSpan? intro = null) =>
            new PlayerSnapshot(PlayerState.Playing, (long)(seconds * Player.SampleRate), TimeSpan.FromSeconds(48), 0, false) { IntroLength = intro };

        Assert.Equal(TimeSpan.FromSeconds(5), DeckWaveform.FilePosition(item, At(3)));
        Assert.Equal(TimeSpan.FromSeconds(5), DeckWaveform.FilePosition(item, At(3, TimeSpan.FromSeconds(4))));
        // Deux tours ajoutés (intro de 12 s au compteur) : tant qu on boucle, la tête reste dans l intro.
        Assert.Equal(TimeSpan.FromSeconds(3), DeckWaveform.FilePosition(item, At(5, TimeSpan.FromSeconds(12))));
        Assert.Equal(TimeSpan.FromSeconds(7), DeckWaveform.FilePosition(item, At(13, TimeSpan.FromSeconds(12))));
        Assert.Equal(TimeSpan.FromSeconds(50), DeckWaveform.FilePosition(item, At(100)));
    }

    [Fact]
    public async Task RepositoryReadsTheStoredWaveformOnDemandOnly()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new MediaItem(0, "a.wav", "A", null, null, null, null, TimeSpan.FromSeconds(1).Ticks, null)], default);
        var item = Assert.Single(await media.ListAsync(default));
        Assert.Null(await media.WaveformAsync(item.Id, default));
        Assert.Null(await media.WaveformAsync(item.Id + 100, default));

        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        await media.SaveAnalysisAsync(pending, new AudioAnalysis(-20, TimeSpan.FromSeconds(1).Ticks, 0, 0, [1, 2, 255]), default);
        Assert.Equal(new byte[] { 1, 2, 255 }, await media.WaveformAsync(item.Id, default));
    }

    public void Dispose() => directory.Delete(true);
}

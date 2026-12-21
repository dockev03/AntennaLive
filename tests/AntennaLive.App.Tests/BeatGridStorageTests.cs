using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Grille de temps enregistrée par l'analyse et réglée à la main (AUD-17).</summary>
public sealed class BeatGridStorageTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    public void Dispose() => directory.Delete(true);

    private async Task<(MediaRepository Media, long Id)> OpenWithTrackAsync(MediaItem? track = null)
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([track ?? new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null)], default);
        return (media, Assert.Single(await media.ListAsync(default)).Id);
    }

    private static AudioAnalysis Analysis(double bpm, double anchorSeconds, double confidence) =>
        new(-20, 10, 0, 0, [1], null, (int)Math.Round(bpm),
            new BeatAnalysis(new BeatGrid(bpm, TimeSpan.FromSeconds(anchorSeconds)), confidence));

    [Fact]
    public async Task TheAnalysisStoresTheGridAndItsReliability()
    {
        var (media, _) = await OpenWithTrackAsync();
        await media.SaveAnalysisAsync(Assert.Single(await media.PendingAnalysisAsync(default)), Analysis(123.45, 0.3, 0.91), default);

        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal(new BeatGrid(123.45, TimeSpan.FromSeconds(0.3)), track.DetectedGrid);
        Assert.Equal(track.DetectedGrid, track.Grid);
        Assert.Equal(0.91, track.GridConfidence);
        Assert.True(track.GridIsReliable);
        Assert.Equal(123, track.BpmDetected);
        Assert.Null(track.ManualGrid);

        // Une analyse en échec efface la grille détectée, comme les autres mesures.
        await media.ReanalyzeAllAsync(default);
        await media.SaveAnalysisAsync(Assert.Single(await media.PendingAnalysisAsync(default)), null, default);
        track = Assert.Single(await media.ListAsync(default));
        Assert.Null(track.Grid);
        Assert.False(track.GridIsReliable);
    }

    [Fact]
    public async Task AGridSetByHandSurvivesANewAnalysisUntilItIsReset()
    {
        var (media, id) = await OpenWithTrackAsync();
        await media.SaveAnalysisAsync(Assert.Single(await media.PendingAnalysisAsync(default)), Analysis(87, 0.1, 0.95), default);
        var detected = Assert.Single(await media.ListAsync(default)).Grid!.Value;

        var doubled = detected.Doubled().Shift(TimeSpan.FromMilliseconds(10));
        Assert.True(await media.SaveBeatGridAsync(id, doubled, BeatGrid.ImposedBpm(detected, doubled), default));
        var track = Assert.Single(await media.ListAsync(default));
        Assert.Equal(doubled, track.Grid);
        Assert.Equal(new BpmChoice(174, BpmSource.Manual), track.BpmValue);

        await media.ReanalyzeAllAsync(default);
        var pending = Assert.Single(await media.PendingAnalysisAsync(default));
        Assert.Equal(174, pending.BpmHint);
        await media.SaveAnalysisAsync(pending, Analysis(87.02, 0.11, 0.6), default);
        track = Assert.Single(await media.ListAsync(default));
        Assert.Equal(doubled, track.Grid);
        Assert.Equal(0.6, track.GridConfidence);
        Assert.False(track.GridIsReliable);

        Assert.True(await media.SaveBeatGridAsync(id, null, null, default));
        track = Assert.Single(await media.ListAsync(default));
        Assert.Equal(new BeatGrid(87.02, TimeSpan.FromSeconds(0.11)), track.Grid);
        Assert.Equal(174, track.BpmManual);

        Assert.False(await media.SaveBeatGridAsync(id + 1, doubled, null, default));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => media.SaveBeatGridAsync(id, doubled, 0, default));
    }

    [Fact]
    public async Task TheTagTempoHelpsTheAnalysisWhenNothingIsImposed()
    {
        var (media, id) = await OpenWithTrackAsync(new MediaItem(0, "a.wav", "A", null, null, null, null, 10, null) { Bpm = 128 });
        Assert.Equal(128, Assert.Single(await media.PendingAnalysisAsync(default)).BpmHint);
        await media.SaveBpmAsync(id, 64, default);
        Assert.Equal(64, Assert.Single(await media.PendingAnalysisAsync(default)).BpmHint);
    }
}

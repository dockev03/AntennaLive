using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Détection des doublons et regroupement des versions (MED-23, MED-27).</summary>
public sealed class DuplicatesVersionsTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private string DatabasePath => Path.Combine(directory.FullName, "studio.db");

    private static byte[] Envelope(int seed, int length = 1800, int noise = 0)
    {
        var random = new Random(seed);
        var noisy = new Random(seed + 1000);
        return Enumerable.Range(0, length).Select(_ =>
            (byte)Math.Clamp(random.Next(20, 220) + (noise == 0 ? 0 : noisy.Next(-noise, noise + 1)), 0, 255)).ToArray();
    }

    private static DuplicateCandidate Track(long id, string? artist, string title, double seconds = 180, byte[]? waveform = null) =>
        new(id, artist, title, TimeSpan.FromSeconds(seconds).Ticks, waveform);

    private static readonly IReadOnlySet<(long, long)> None = new HashSet<(long, long)>();

    [Fact]
    public void NormalizeIgnoresCaseAccentsAndPunctuation()
    {
        Assert.Equal("desenchantee mylene farmer", MediaIdentity.Normalize("  Désenchantée -- Mylène  FARMER! "));
        Assert.Equal("", MediaIdentity.Normalize(" ... "));
        Assert.Null(MediaIdentity.DuplicateKey(null, "Titre"));
        Assert.Null(MediaIdentity.DuplicateKey("Artiste", "  "));
        Assert.Equal(MediaIdentity.DuplicateKey("Mylène Farmer", "Désenchantée"),
            MediaIdentity.DuplicateKey("MYLENE FARMER", "desenchantee"));
    }

    [Theory]
    [InlineData("Titre (Radio Edit)", "Titre", "Radio Edit")]
    [InlineData("Titre - Extended Mix", "Titre", "Extended Mix")]
    [InlineData("Titre [Version Longue]", "Titre", "Version Longue")]
    [InlineData("Titre (Live) [Remastered 2011]", "Titre", "Live, Remastered 2011")]
    [InlineData("Titre (feat. Autre)", "Titre (feat. Autre)", null)]
    [InlineData("Titre - Partie 2", "Titre - Partie 2", null)]
    [InlineData("(Radio Edit)", "(Radio Edit)", null)]
    [InlineData("Titre", "Titre", null)]
    public void SplitVersionExtractsTheVersionMark(string title, string baseTitle, string? mark)
    {
        var split = MediaIdentity.SplitVersion(title);
        Assert.Equal(baseTitle, split.BaseTitle);
        Assert.Equal(mark, split.Mark);
    }

    [Fact]
    public void SameArtistAndTitleAreDuplicatesButAnotherVersionIsNot()
    {
        var groups = DuplicateFinder.Find(
        [
            Track(1, "Mylène Farmer", "Désenchantée"),
            Track(2, "MYLENE FARMER", "desenchantee"),
            Track(3, "Mylène Farmer", "Désenchantée (Radio Edit)"),
            Track(4, null, "Intro"),
            Track(5, null, "Intro")
        ], None);

        var group = Assert.Single(groups);
        Assert.Equal([1L, 2L], group.Ids);
        Assert.Equal(DuplicateReason.Metadata, group.Reasons);
    }

    [Fact]
    public void TheSameRecordingIsFoundBySlightlyDifferentWaveformsAndDurations()
    {
        var groups = DuplicateFinder.Find(
        [
            Track(1, "A", "Premier", 200.0, Envelope(1)),
            Track(2, "B", "Autre nom", 200.4, Envelope(1, noise: 3)),
            Track(3, "C", "Etranger", 200.2, Envelope(2)),
            Track(4, "D", "Plus long", 204.0, Envelope(1))
        ], None);

        var group = Assert.Single(groups);
        Assert.Equal([1L, 2L], group.Ids);
        Assert.Equal(DuplicateReason.Audio, group.Reasons);
    }

    [Fact]
    public void AnEncoderDelayOfOneCellStillMatches()
    {
        var original = Envelope(7);
        var delayed = new byte[original.Length];
        Array.Copy(original, 0, delayed, 1, original.Length - 1);
        Assert.Single(DuplicateFinder.Find([Track(1, "A", "X", 180, original), Track(2, "B", "Y", 180, delayed)], None));
    }

    [Fact]
    public void AFlatOrTooShortWaveformProvesNothing()
    {
        var flat = Enumerable.Repeat((byte)100, 1800).ToArray();
        Assert.Empty(DuplicateFinder.Find([Track(1, "A", "X", 180, flat), Track(2, "B", "Y", 180, flat)], None));
        var shortWave = Envelope(3, 20);
        Assert.Empty(DuplicateFinder.Find([Track(1, "A", "X", 2, shortWave), Track(2, "B", "Y", 2, shortWave)], None));
    }

    [Fact]
    public void BothReasonsAreReportedAndASkippedPairIsNotReportedAgain()
    {
        var wave = Envelope(5);
        var tracks = new[]
        {
            Track(1, "A", "Titre", 180, wave),
            Track(2, "A", "Titre", 180, wave),
            Track(3, "Z", "Ailleurs", 180, wave)
        };
        var group = Assert.Single(DuplicateFinder.Find(tracks, None));
        Assert.Equal([1L, 2L, 3L], group.Ids);
        Assert.Equal(DuplicateReason.Metadata | DuplicateReason.Audio, group.Reasons);

        var skipped = new HashSet<(long, long)> { DuplicateFinder.Pair(2, 1), DuplicateFinder.Pair(1, 3), DuplicateFinder.Pair(2, 3) };
        Assert.Empty(DuplicateFinder.Find(tracks, skipped));
    }

    [Fact]
    public void VersionsOfTheSameWorkAreSuggestedUnlessAlreadyGroupedOrPlainCopies()
    {
        var suggestions = VersionSuggester.Suggest(
        [
            new(1, "Artiste", "Titre", null),
            new(2, "Artiste", "Titre (Radio Edit)", null),
            new(3, "artiste", "TITRE - Extended Mix", null),
            new(4, "Autre", "Chanson", null),
            new(5, "Autre", "Chanson", null),
            new(6, "Groupé", "Hymne", 9),
            new(7, "Groupé", "Hymne (Live)", 9),
            new(8, null, "Sans artiste (Remix)", null),
            new(9, null, "Sans artiste", null)
        ]);

        var suggestion = Assert.Single(suggestions);
        Assert.Equal([1L, 2L, 3L], suggestion.Ids);
        Assert.Equal("Titre", suggestion.BaseTitle);
    }

    private async Task<(MediaRepository Media, MediaVersionRepository Versions)> OpenAsync()
    {
        var database = new StudioDatabase(DatabasePath);
        await database.InitializeAsync(default);
        return (new MediaRepository(database), new MediaVersionRepository(database));
    }

    private static async Task<long[]> AddAsync(MediaRepository media, params (string Title, string? Artist)[] tracks)
    {
        await media.SaveBatchAsync([.. tracks.Select((track, i) => new MediaItem(0, $"C:\\musique\\{i}.wav", track.Title,
            track.Artist, null, null, null, TimeSpan.FromMinutes(3).Ticks, null))], default);
        return (await media.ListByIdAsync(100, default)).Select(item => item.Id).ToArray();
    }

    [Fact]
    public async Task GroupingMergesExistingWorksAndUngroupingDissolvesSmallOnes()
    {
        var (media, versions) = await OpenAsync();
        var ids = await AddAsync(media, ("A", "X"), ("A (Remix)", "X"), ("A (Live)", "X"), ("B", "Y"));

        long first = Assert.NotNull(await versions.GroupAsync([ids[0], ids[1]], default));
        Assert.Null(await versions.GroupAsync([ids[3]], default));
        Assert.Null(await versions.GroupAsync([ids[3], 9999], default));

        long merged = Assert.NotNull(await versions.GroupAsync([ids[1], ids[2]], default));
        Assert.Equal(first, merged);
        var grouped = (await media.ListAsync(default)).Where(item => item.WorkId == merged).Select(item => item.Id).Order().ToArray();
        Assert.Equal(ids[..3], grouped);

        await versions.UngroupAsync([ids[2]], default);
        Assert.Equal([ids[0], ids[1]], (await media.ListAsync(default)).Where(item => item.WorkId is not null).Select(item => item.Id).Order());

        await versions.UngroupAsync([ids[0]], default);
        Assert.All(await media.ListAsync(default), item => Assert.Null(item.WorkId));
        using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM media_work";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    [Fact]
    public async Task SkippedPairsAreRememberedAndCandidatesCarryTheWaveform()
    {
        var (media, versions) = await OpenAsync();
        var ids = await AddAsync(media, ("A", "X"), ("A", "X"), ("A", "X"));
        foreach (var pending in await media.PendingAnalysisAsync(default))
            await media.SaveAnalysisAsync(pending, new AudioAnalysis(-14, TimeSpan.FromMinutes(3).Ticks, 0, 0, Envelope(4)), default);

        var candidates = await versions.DuplicateCandidatesAsync(default);
        Assert.Equal(3, candidates.Count);
        Assert.All(candidates, candidate => Assert.Equal(1800, candidate.Waveform!.Length));
        Assert.Single(DuplicateFinder.Find(candidates, await versions.NotDuplicatesAsync(default)));

        await versions.MarkNotDuplicateAsync([ids[2], ids[0], ids[1]], default);
        await versions.MarkNotDuplicateAsync([ids[0], ids[1]], default);
        var skipped = await versions.NotDuplicatesAsync(default);
        Assert.Equal(3, skipped.Count);
        Assert.Empty(DuplicateFinder.Find(candidates, skipped));
    }

    [Fact]
    public async Task ImportWarnsOfAProbableDuplicateWithoutRefusingIt()
    {
        var (media, _) = await OpenAsync();
        string Copy(string name, string title, string artist)
        {
            string path = Path.Combine(directory.FullName, name);
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "silence.wav"), path);
            using var file = TagLib.File.Create(path);
            file.Tag.Title = title;
            file.Tag.Performers = [artist];
            file.Save();
            return path;
        }
        var importer = new MediaImporter(media);
        var first = Copy("un.wav", "Désenchantée", "Mylène Farmer");
        var second = Copy("deux.wav", "DESENCHANTEE", "mylene farmer");
        var other = Copy("trois.wav", "Autre", "Mylène Farmer");

        var firstReport = await importer.ImportAsync([first], null, null, default);
        Assert.DoesNotContain(firstReport.Issues, issue => issue.Finding == ImportFinding.PossibleDuplicate);

        var report = await importer.ImportAsync([first, second, other], null, null, default);
        var issue = Assert.Single(report.Issues, issue => issue.Finding == ImportFinding.PossibleDuplicate);
        Assert.True(issue.IsWarning);
        Assert.Equal(second, issue.Path);
        Assert.Equal(3, (await media.ListAsync(default)).Count);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

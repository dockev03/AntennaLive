using System.IO;
using System.Net;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;
using NAudio.MediaFoundation;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class PortalAirSourceTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 17, 0, 0, TimeSpan.Zero);

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly ManualTime time = new(new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero));
    private readonly FakePortal fake;
    private readonly PortalClient client;

    public PortalAirSourceTests()
    {
        fake = new(time);
        client = new(fake, time);
    }

    public void Dispose()
    {
        client.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }

    private string Cache => Path.Combine(directory.FullName, "portal");

    private static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(value);

    private async Task<PortalAirSource> SourceAsync(bool paired = true)
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var preferences = new PortalPreferences(new SettingRepository(database), new SecretProtector());
        if (paired)
            await preferences.SaveAsync(new Uri("https://portail.test/"), FakePortal.Token, "Studio", default);
        return new PortalAirSource(preferences, client, Cache);
    }

    private byte[] Mp3(double seconds)
    {
        string path = Path.Combine(directory.FullName, "sound.mp3");
        var format = new WaveFormat(44100, 16, 2);
        using (var source = new RawSourceWaveStream(new MemoryStream(new byte[(int)(seconds * 44100) * 4]), format))
        {
            MediaFoundationApi.Startup();
            MediaFoundationEncoder.EncodeToMp3(source, path, 128000);
        }
        return File.ReadAllBytes(path);
    }

    private void Publish(double from, double to) => fake.ArchiveSpans.Add((Start.AddSeconds(from), Start.AddSeconds(to)));

    [Fact]
    public async Task TheRangeIsTheOneOfThePortalAndAnEmptyArchiveHasNone()
    {
        var source = await SourceAsync();
        Assert.Null(await source.GetRangeAsync(default));

        Publish(0, 60);
        Publish(120, 180);

        var range = await source.GetRangeAsync(default);
        Assert.Equal((Start.UtcDateTime, Start.AddSeconds(180).UtcDateTime), (range!.OldestUtc, range.NewestUtc));
    }

    [Fact]
    public async Task EachSpanIsPlacedAtItsTimeAndTheRestIsAGap()
    {
        fake.ArchiveSound = Mp3(10);
        Publish(10, 20);
        Publish(40, 50);
        fake.ArchiveFallbacks.Add((Start.AddSeconds(42), Start.AddSeconds(44)));
        var source = await SourceAsync();

        var passage = await source.OpenAsync(Start.UtcDateTime, Start.AddSeconds(60).UtcDateTime, default);

        Assert.Equal(2, fake.ArchiveListened.Count);
        Assert.NotNull(passage.Peaks);
        Assert.Equal(4, passage.Gaps.Count);
        Assert.Equal(10, passage.Gaps[0].End.TotalSeconds, 0.2);
        Assert.Equal(20, passage.Gaps[1].Start.TotalSeconds, 0.2);
        Assert.Equal(40, passage.Gaps[1].End.TotalSeconds, 0.2);
        Assert.Equal((Seconds(42), Seconds(44)), (passage.Gaps[2].Start, passage.Gaps[2].End));
        Assert.Empty(Directory.GetFiles(Cache, "*.mp3", SearchOption.AllDirectories));

        string extract = Path.Combine(directory.FullName, "extract.wav");
        await passage.ExportAsync(Seconds(5), Seconds(15), extract, default);
        using (var reader = new WaveFileReader(extract))
            Assert.Equal(10, reader.TotalTime.TotalSeconds, 2);

        ((IDisposable)passage).Dispose();
        Assert.Empty(Directory.GetFileSystemEntries(Cache));
    }

    [Fact]
    public async Task ALongSpanIsStoredAsOneFilePerMinute()
    {
        fake.ArchiveSound = Mp3(130);
        Publish(0, 130);
        var source = await SourceAsync();

        var passage = await source.OpenAsync(Start.UtcDateTime, Start.AddSeconds(130).UtcDateTime, default);

        Assert.Equal(3, Directory.GetFiles(Cache, "*.wav", SearchOption.AllDirectories).Length);
        Assert.Empty(passage.Gaps);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, nameof(AirReplayText.PortalOutdated))]
    [InlineData(HttpStatusCode.Unauthorized, nameof(AirReplayText.PortalRevoked))]
    [InlineData(HttpStatusCode.InternalServerError, nameof(AirReplayText.PortalError))]
    public async Task ARefusalSaysWhyAndKeepsNothing(HttpStatusCode status, string text)
    {
        fake.ArchiveAnswer = status;
        var source = await SourceAsync();

        var error = await Assert.ThrowsAsync<AirSourceException>(() => source.GetRangeAsync(default));

        Assert.Equal((string)typeof(AirReplayText).GetProperty(text)!.GetValue(null)!, error.Message);
        Assert.DoesNotContain(FakePortal.Token, error.ToString());
    }

    [Fact]
    public async Task AnUnreachableOrUnpairedPortalIsSaidSo()
    {
        var unpaired = await SourceAsync(paired: false);
        Assert.False(unpaired.IsAvailable);
        Assert.Equal(AirReplayText.PortalNotPaired,
            (await Assert.ThrowsAsync<AirSourceException>(() => unpaired.GetRangeAsync(default))).Message);

        var source = await SourceAsync();
        fake.Online = false;
        Assert.Equal(AirReplayText.PortalUnreachable, (await Assert.ThrowsAsync<AirSourceException>(
            () => source.OpenAsync(Start.UtcDateTime, Start.AddMinutes(5).UtcDateTime, default))).Message);
    }

    [Fact]
    public async Task TheWindowSwitchesToTheArchiveForgetsTheSelectionAndSurvivesItsLoss()
    {
        fake.ArchiveSound = Mp3(10);
        Publish(0, 10);
        var source = await SourceAsync();
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        var media = new MediaRepository(database);
        var model = new AirReplayViewModel(new Audio.LocalAirSource(Path.Combine(directory.FullName, "airbuffer")),
            new CategoryRepository(database), new Library.MediaImporter(media), media, directory.FullName,
            Path.Combine(directory.FullName, "preview"), new ReplayClock(), source);
        await model.RefreshAsync();
        Assert.Empty(fake.Requests); // Le tampon local d'abord : rien n'est demandé au portail.

        model.SelectedSource = model.Sources[1];
        await model.Loaded;
        Assert.Equal((Start.UtcDateTime, AirReplayText.ArchiveNote), (model.Passage!.StartUtc, model.Note));
        model.SetStart(Seconds(1));
        model.SetEnd(Seconds(3));
        Assert.True(model.CanSend);

        fake.Online = false;
        await model.RefreshAsync();
        Assert.Equal((AirReplayText.PortalUnreachable, false), (model.Message, model.CanSend));
        Assert.Null(model.Passage);
        Assert.Empty(Directory.GetFileSystemEntries(Cache));

        model.SelectedSource = model.Sources[0];
        await model.Loaded;
        Assert.Equal((AirReplayText.NoSound, "", (TimeSpan?)null), (model.Message, model.Note, model.Start));
    }
}

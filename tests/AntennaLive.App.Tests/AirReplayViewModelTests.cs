using System.Globalization;
using System.IO;
using AntennaLive.Audio;
using AntennaLive.Data;
using AntennaLive.Library;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Une heure après le début des sons des essais.</summary>
internal sealed class ReplayClock : AntennaLive.Core.IClock
{
    public DateTimeOffset Now => new(2026, 12, 28, 18, 0, 0, TimeSpan.Zero);
}

public sealed class AirReplayViewModelTests : IDisposable
{
    private const int Rate = 8000;
    private static readonly DateTime Start = new(2026, 12, 28, 17, 0, 0, DateTimeKind.Utc);

    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly List<string> played = [];
    private StudioDatabase? database;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }

    private string Buffer => Path.Combine(directory.FullName, "airbuffer");
    private string Previews => Path.Combine(Buffer, "preview");

    private static TimeSpan Seconds(double value) => TimeSpan.FromSeconds(value);

    private void Add(double second, double length)
    {
        Directory.CreateDirectory(Buffer);
        string path = Path.Combine(Buffer,
            Start.AddSeconds(second).ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".wav");
        using var writer = new WaveFileWriter(path, new WaveFormat(Rate, 16, 1));
        writer.Write(new byte[(int)(length * Rate) * 2]);
    }

    private async Task<AirReplayViewModel> OpenAsync()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var model = new AirReplayViewModel(new LocalAirSource(Buffer), new CategoryRepository(database), new MediaImporter(media),
            media, Path.Combine(directory.FullName, "recordings"), Previews, new ReplayClock())
        {
            Play = path =>
            {
                played.Add(path);
                return Task.FromResult("");
            }
        };
        await model.RefreshAsync();
        return model;
    }

    private static double LengthOf(string path)
    {
        using var reader = new WaveFileReader(path);
        return reader.TotalTime.TotalSeconds;
    }

    [Fact]
    public async Task AnEmptyBufferSaysSoAndAllowsNothing()
    {
        var model = await OpenAsync();

        Assert.Null(model.Passage);
        Assert.Equal((AirReplayText.NoSound, false, false), (model.Message, model.CanListen, model.CanSend));
    }

    [Fact]
    public async Task TheWindowShowsTheLatestSoundAndMovesByHalfItsWidth()
    {
        for (int minute = 0; minute < 20; minute++)
            Add(minute * 60, 60);
        var model = await OpenAsync();
        model.SelectedSpan = model.Spans[0];
        await model.Loaded;
        Assert.Equal(Start.AddMinutes(15), model.Passage!.StartUtc);

        await model.EarlierAsync();
        Assert.Equal(Start.AddMinutes(12.5), model.Passage!.StartUtc);
        await model.LaterAsync();
        await model.LaterAsync();
        Assert.Equal(Start.AddMinutes(15), model.Passage!.StartUtc);
    }

    [Fact]
    public async Task TheSelectionKeepsItsRealTimeWhenTheWindowMoves()
    {
        for (int minute = 0; minute < 20; minute++)
            Add(minute * 60, 60);
        var model = await OpenAsync();
        model.SelectedSpan = model.Spans[0];
        await model.Loaded;
        model.SetStart(Seconds(30));
        model.SetEnd(Seconds(40));
        var picked = model.Passage!.StartUtc + Seconds(30);

        await model.EarlierAsync();

        Assert.Equal(picked, model.Passage!.StartUtc + model.Start!.Value);
        Assert.True(model.CanSend);
    }

    [Fact]
    public async Task ABoundThatNoLongerFollowsIsForgottenByTheButtonsAndStopsTheDrag()
    {
        Add(0, 60);
        var model = await OpenAsync();
        model.SetStart(Seconds(10));
        model.SetEnd(Seconds(20));

        model.Drag(true, Seconds(30));
        Assert.Equal((Seconds(19.9), Seconds(20)), (model.Start!.Value, model.End!.Value));

        model.SetStart(Seconds(30));
        Assert.Equal((Seconds(30), (TimeSpan?)null), (model.Start!.Value, model.End));
        Assert.False(model.CanSend);
    }

    [Fact]
    public async Task ListeningPlaysTheSelectionOrFromTheCursor()
    {
        Add(0, 60);
        var model = await OpenAsync();
        model.Cursor = Seconds(45);
        await model.ListenAsync();
        Assert.Equal(15, LengthOf(played[^1]), 3);

        model.SetStart(Seconds(10));
        model.SetEnd(Seconds(12));
        model.PlayedPosition = () => Seconds(1);
        await model.ListenAsync();
        Assert.Equal(2, LengthOf(played[^1]), 3);
        Assert.Equal(Seconds(11), model.Playhead);

        await model.CloseAsync();
        Assert.Empty(Directory.GetFiles(Previews));
        Assert.Null(model.Playhead);
    }

    [Fact]
    public async Task APreviewThatCannotBeHeardSaysWhy()
    {
        Add(0, 60);
        var model = await OpenAsync();
        model.Play = _ => Task.FromResult("pas de casque");

        await model.ListenAsync();

        Assert.Equal("pas de casque", model.Status);
        Assert.Null(model.Playhead);
    }

    [Fact]
    public async Task SendingStoresTheExtractAndLoadsACartridge()
    {
        Add(0, 60);
        var model = await OpenAsync();
        long? loaded = null;
        int changes = 0;
        model.LoadIntoCartridge = id =>
        {
            loaded = id;
            return Task.FromResult<int?>(3);
        };
        model.LibraryChanged += () => changes++;
        model.SetStart(Seconds(5));
        model.SetEnd(Seconds(8));

        await model.SendAsync();

        var track = Assert.Single(await new MediaRepository(database!).ListAsync(default));
        Assert.Equal(string.Format(AirReplayText.FileName,
            Start.AddSeconds(5).ToLocalTime().ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture)), track.Title);
        Assert.Equal(3, track.Duration.TotalSeconds, 1);
        Assert.Equal((track.Id, 1), (loaded!.Value, changes));
        Assert.Equal(string.Format(AirReplayText.Sent, track.Title, 3), model.Status);
    }

    [Fact]
    public async Task WithoutAFreeCartridgeTheExtractStaysInTheLibrary()
    {
        Add(0, 60);
        var model = await OpenAsync();
        model.LoadIntoCartridge = _ => Task.FromResult<int?>(null);
        model.SetStart(Seconds(5));
        model.SetEnd(Seconds(8));

        await model.SendAsync();

        var track = Assert.Single(await new MediaRepository(database!).ListAsync(default));
        Assert.Equal(string.Format(AirReplayText.NoFreeCartridge, track.Title), model.Status);
    }

    [Fact]
    public async Task GoingToATimeCentresTheWindowOnIt()
    {
        for (int minute = 0; minute < 40; minute++)
            Add(minute * 60, 60);
        var model = await OpenAsync();
        var wanted = Start.AddMinutes(20).ToLocalTime();

        model.GoToText = wanted.ToString("HH:mm", CultureInfo.InvariantCulture);
        await model.GoToAsync();
        Assert.Equal(Start.AddMinutes(12.5), model.Passage!.StartUtc);

        model.GoToText = wanted.ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture);
        await model.GoToAsync();
        Assert.Equal(Start.AddMinutes(12.5), model.Passage!.StartUtc);

        model.GoToText = "hier";
        await model.GoToAsync();
        Assert.Equal((AirReplayText.GoToInvalid, Start.AddMinutes(12.5)), (model.Status, model.Passage!.StartUtc));
    }

    [Fact]
    public async Task MoreThanTenMinutesCannotBeSent()
    {
        for (int minute = 0; minute < 12; minute++)
            Add(minute * 60, 60);
        var model = await OpenAsync();

        model.SetStart(Seconds(0));
        model.SetEnd(Seconds(601));

        Assert.Equal((false, false), (model.CanListen, model.CanSend));
        Assert.Contains(string.Format(AirReplayText.TooLong, 10), model.SelectionText);
    }
}

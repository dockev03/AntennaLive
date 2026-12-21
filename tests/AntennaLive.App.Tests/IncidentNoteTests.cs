using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class IncidentNoteTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly ManualTime time = new();

    private async Task<(RegieColumnModel Model, IncidentNoteRepository Incidents)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var incidents = new IncidentNoteRepository(database);
        var model = new RegieColumnModel(new SettingRepository(database), new MediaNoteRepository(database), time, incidents)
        {
            Author = () => "Camille",
            CurrentRundown = () => 4
        };
        return (model, incidents);
    }

    private Task<IncidentNote[]> AllAsync(IncidentNoteRepository incidents) =>
        incidents.ReadAsync(DateTimeOffset.MinValue, DateTimeOffset.MaxValue, default);

    [Fact]
    public async Task TheTimeIsTheOneOfTheClickNotOfTheValidation()
    {
        var (model, incidents) = await OpenAsync();
        var clicked = time.GetUtcNow();
        var draft = model.BeginIncident()!;
        time.Advance(45);

        Assert.True(await model.SaveIncidentAsync(draft, "  Larsen sur le micro 2  ", default));

        var note = Assert.Single(await AllAsync(incidents));
        Assert.Equal((clicked, "Camille", (long?)4, "Larsen sur le micro 2"),
            (note.RecordedUtc, note.Author, note.RundownId, note.Text));
        Assert.Equal("09:59 · Larsen sur le micro 2", Assert.Single(model.RecentIncidents));
    }

    [Fact]
    public async Task AnEmptyTextIsRefused()
    {
        var (model, incidents) = await OpenAsync();
        Assert.False(await model.SaveIncidentAsync(model.BeginIncident()!, "   ", default));
        Assert.Empty(await AllAsync(incidents));
    }

    [Fact]
    public async Task NothingIsRecordedDuringARehearsal()
    {
        var (model, _) = await OpenAsync();
        model.IsRehearsing = () => true;
        Assert.Null(model.BeginIncident());
        Assert.Equal(RegieText.IncidentRehearsal, model.IncidentStatus);
    }

    [Fact]
    public async Task TheColumnShowsTheThreeLatestNotesAfterAReload()
    {
        var (model, _) = await OpenAsync();
        foreach (var text in new[] { "un", "deux", "trois", "quatre" })
        {
            await model.SaveIncidentAsync(model.BeginIncident()!, text, default);
            time.Advance(60);
        }

        var (reopened, _) = await OpenAsync();
        await reopened.LoadAsync(default);

        Assert.Equal(["10:02 · quatre", "10:01 · trois", "10:00 · deux"], reopened.RecentIncidents);
    }

    [Fact]
    public void TheBroadcastLogShowsTheNotesAtTheirTime()
    {
        var at = time.GetUtcNow().UtcTicks;
        AsRunEntry Play(string id, long ticks) => new(id, ticks, "DeckA", 1, 4, null, id, null);

        var merged = AsRunWindow.Merge([Play("avant", at - 1), Play("après", at + 1)],
            [new IncidentNote(2, at, "Camille", 4, "Coupure")]);

        Assert.Equal(["avant", "Coupure", "après"], merged.Select(entry => entry.Title));
        Assert.Equal((AsRunWindow.IncidentSource, "Camille", (long?)null), (merged[1].Source, merged[1].Artist, merged[1].MediaId));
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

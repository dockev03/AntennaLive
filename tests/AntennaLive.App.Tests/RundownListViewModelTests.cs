using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Gestion et relecture des conducteurs enregistrés (CON-16), lignes spéciales (CON-13).</summary>
public sealed class RundownListViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly FakeHost host = new();
    private StudioDatabase database = null!;
    private RundownRepository rundowns = null!;
    private RundownStore store = null!;

    private async Task<RundownListViewModel> CreateAsync()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        rundowns = new RundownRepository(database, TimeProvider.System);
        store = new RundownStore(rundowns, new MediaRepository(database), new CategoryRepository(database),
            new SettingRepository(database), new FixedClock());
        return new RundownListViewModel(store, host);
    }

    [Fact]
    public async Task CreatesADatedRundownAndRenamesIt()
    {
        var model = await CreateAsync();
        await model.LoadAsync();
        Assert.False(model.HasSelection);
        await model.CreateAsync();
        Assert.Equal(("Conducteur du 17/12/2026", "17/12/2026"), (model.Selected!.Name, model.Selected.Date));
        host.OpenId = model.Selected.Info.Id;

        model.Name = " ";
        await model.SaveAsync();
        Assert.Equal(RundownText.NameInvalid, model.Status);
        model.Name = "Matinale";
        model.Date = new DateTime(2026, 12, 20);
        await model.SaveAsync();
        Assert.Equal(RundownText.Saved, model.Status);
        Assert.Equal(("Matinale", "20/12/2026", RundownText.Current),
            (model.Selected!.Name, model.Selected.Date, model.Selected.Mark));
        Assert.Equal("Matinale", host.LastRenamed?.Name);
    }

    [Fact]
    public async Task OpeningSavesAPendingNameFirst()
    {
        var model = await CreateAsync();
        await model.CreateAsync();
        model.Name = "Soirée";
        Assert.True(await model.OpenAsync());
        Assert.Equal("Soirée", (await rundowns.GetAsync(host.OpenId!.Value, default))!.Name);
        host.Accepts = false;
        Assert.False(await model.OpenAsync());
    }

    [Fact]
    public async Task DuplicatingTheOpenRundownSavesItFirstAndKeepsTheNameShort()
    {
        var model = await CreateAsync();
        var source = await rundowns.AddAsync(new string('n', RundownRepository.MaxNameLength), null, default);
        host.OpenId = source.Id;
        await model.LoadAsync();
        int flushes = host.Flushes;
        await model.DuplicateAsync();
        Assert.Equal(flushes + 1, host.Flushes);
        Assert.Equal(RundownText.Duplicated, model.Status);
        Assert.Equal(RundownRepository.MaxNameLength, model.Selected!.Name.Length);
        Assert.EndsWith("(copie)", model.Selected.Name);

        host.Saves = false;
        model.Selected = model.Rundowns.Single(choice => choice.IsOpen);
        await model.DuplicateAsync();
        Assert.Equal(RundownText.Failed, model.Status);
        Assert.Equal(2, (await rundowns.ListAsync(default)).Count);
    }

    [Fact]
    public async Task TheOpenRundownCannotBeDeletedAndDeletionAsksFirst()
    {
        var model = await CreateAsync();
        await model.CreateAsync();
        host.OpenId = model.Selected!.Info.Id;
        await model.DeleteAsync();
        Assert.Equal(RundownText.CurrentNotDeletable, model.Status);

        await model.CreateAsync();
        host.Accepts = false;
        await model.DeleteAsync();
        Assert.Equal(2, model.Rundowns.Count);
        host.Accepts = true;
        await model.DeleteAsync();
        Assert.Equal(host.OpenId, Assert.Single(model.Rundowns).Info.Id);
    }

    [Fact]
    public async Task TheLastRundownComesBackWithItsMediaAndPlayedLines()
    {
        await CreateAsync();
        var first = await store.OpenLastAsync(default);
        Assert.Empty(first.Rows);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new(0, "a.wav", "Titre", null, null, null, null, TimeSpan.FromSeconds(9).Ticks, 1)], default);
        long id = (await media.ListAsync(default)).Single().Id;
        var started = new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.FromHours(1));
        await rundowns.SaveItemsAsync(first.Info.Id,
        [
            new(Guid.NewGuid(), RundownItemKind.Track, id, "Ancien titre", null, default, RundownTransition.Fade, started),
            new(Guid.NewGuid(), RundownItemKind.Microphone, null, "Météo", null, TimeSpan.FromSeconds(90), default, null),
            new(Guid.NewGuid(), RundownItemKind.Track, null, "Disparu", null, TimeSpan.FromSeconds(30), default, null)
        ], default);

        var again = await store.OpenLastAsync(default);
        Assert.Equal(first.Info.Id, again.Info.Id);
        Assert.Equal(["Titre", "Météo", "Disparu"], again.Rows.Select(row => row.Title));
        var (track, speech, missing) = (again.Rows[0], again.Rows[1], again.Rows[2]);
        Assert.True(track.IsPlayable && track.IsPlayed && track.HasStarted);
        Assert.Equal((RundownTransition.Fade, "0:09"), (track.Transition, track.DurationText));
        Assert.Equal((RundownText.BadgeMicrophone, "1:30", ""), (speech.Badge, speech.DurationText, speech.IntroText));
        Assert.True(missing.IsMissing && missing.Failed);
        missing.Retry();
        Assert.True(missing.Failed);
        Assert.Equal((RundownText.BadgeMissing, "0:30"), (missing.Badge, missing.DurationText));
    }

    [Theory]
    [InlineData("\"texte\"")]
    [InlineData("12345")]
    public async Task AnUnusableLastRundownGivesANewOne(string stored)
    {
        await CreateAsync();
        await new SettingRepository(database).SetAsync(RundownStore.LastKey, stored, default);
        var opened = await store.OpenLastAsync(default);
        Assert.Equal("Conducteur du 17/12/2026", opened.Info.Name);
        Assert.Equal(opened.Info.Id, (await store.OpenLastAsync(default)).Info.Id);
    }

    [Theory]
    [InlineData("1:30", 90)]
    [InlineData(" 01:05 ", 65)]
    [InlineData("59:59", 3599)]
    [InlineData("0:00", null)]
    [InlineData("90", null)]
    [InlineData("1:75", null)]
    [InlineData("-1:00", null)]
    public void SpeechDurationsAreMinutesAndSeconds(string text, int? seconds)
    {
        Assert.Equal(seconds is not null, RundownItemDialog.TryParseDuration(text, out var duration));
        if (seconds is { } expected)
            Assert.Equal(expected, duration.TotalSeconds);
    }

    [Fact]
    public void ASpecialLineCarriesNoMedia()
    {
        Assert.Throws<ArgumentException>(() => RundownRow.Special(RundownItemKind.Track, "X"));
        var stop = RundownRow.Special(RundownItemKind.Stop, "", TimeSpan.FromSeconds(5));
        Assert.Equal((TimeSpan.Zero, "", false, false), (stop.Duration, stop.DurationText, stop.IsPlayable, stop.IsMissing));
        Assert.Throws<InvalidOperationException>(() => stop.Media);
        var speech = RundownRow.Special(RundownItemKind.Microphone, "A", TimeSpan.FromSeconds(5));
        var edited = speech.WithText("B", TimeSpan.FromSeconds(8));
        Assert.Equal((speech.Id, "B", 8d), (edited.Id, edited.Display.Title, edited.Duration.TotalSeconds));
        var copy = speech.CopyForReplay();
        Assert.NotEqual(speech.Id, copy.Id);
        Assert.Equal(speech.Duration, copy.Duration);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 12, 17, 23, 30, 0, TimeSpan.FromHours(1));
    }

    private sealed class FakeHost : IRundownHost
    {
        public long? OpenId { get; set; }
        public bool Accepts { get; set; } = true;
        public bool Saves { get; set; } = true;
        public int Flushes { get; private set; }
        public RundownInfo? LastRenamed { get; private set; }

        public Task<bool> OpenRundownAsync(long id)
        {
            if (Accepts)
                OpenId = id;
            return Task.FromResult(Accepts);
        }

        public Task<bool> FlushAsync()
        {
            Flushes++;
            return Task.FromResult(Saves);
        }

        public void Renamed(RundownInfo info) => LastRenamed = info;
        public bool Confirm(string question) => Accepts;
    }
}

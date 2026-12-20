using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Modèles d'émission (CON-21) : construction des lignes, enregistrement, génération d'un conducteur vierge.</summary>
public sealed class ClockTemplateTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private static ClockSlot Track(double minutes = 3.5, long? category = null) =>
        new(ClockSlotKind.Track, "Titre", TimeSpan.FromMinutes(minutes), category);

    private async Task<StudioDatabase> CreateDatabaseAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        return database;
    }

    [Fact]
    public void BuildKeepsTheSlotOrderAndMapsEachKindToARundownLine()
    {
        var template = new ClockTemplate(1, "Heure", TimeSpan.FromHours(1), [
            new(ClockSlotKind.Jingle, "Jingle", TimeSpan.FromSeconds(15)),
            Track(),
            new(ClockSlotKind.Advert, "Pub", TimeSpan.FromMinutes(3)),
            new(ClockSlotKind.Chronicle, "Chronique", TimeSpan.FromMinutes(4)),
            new(ClockSlotKind.Stop, "Arrêt", TimeSpan.Zero),
            new(ClockSlotKind.Note, "Consigne", TimeSpan.Zero)]);

        var lines = ClockBuilder.Build(template);

        Assert.Equal([RundownItemKind.Note, RundownItemKind.Note, RundownItemKind.Note, RundownItemKind.Microphone,
            RundownItemKind.Stop, RundownItemKind.Note], lines.Select(line => line.Kind));
        // Seule une prise de parole a une durée dans le conducteur : un emplacement musical ne joue jamais.
        Assert.Equal([TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.Zero, TimeSpan.Zero],
            lines.Select(line => line.Duration));
        Assert.Equal(["Jingle", "Titre", "Pub", "Chronique", "Arrêt", "Consigne"], lines.Select(line => line.Slot.Label));
    }

    [Fact]
    public void GapIsTheTargetMinusThePlannedLength()
    {
        var short1 = new ClockTemplate(1, "A", TimeSpan.FromMinutes(60), [Track(10), Track(20)]);
        var over = new ClockTemplate(2, "B", TimeSpan.FromMinutes(20), [Track(10), Track(20)]);
        Assert.Equal(TimeSpan.FromMinutes(30), short1.Gap);
        Assert.Equal(TimeSpan.FromMinutes(-10), over.Gap);
        Assert.Equal(TimeSpan.Zero, new ClockTemplate(3, "C", TimeSpan.FromMinutes(30), [Track(10), Track(20)]).Gap);
    }

    [Fact]
    public async Task TemplatesAreSavedReplacedKeepingTheSlotOrderAndDeleted()
    {
        var clocks = new ClockRepository(await CreateDatabaseAsync());
        var saved = (await clocks.SaveAsync(new(0, "  Matinale  ", TimeSpan.FromHours(1),
            [new(ClockSlotKind.Jingle, "J", TimeSpan.FromSeconds(10)), Track(), Track(4)]), default))!;
        Assert.Equal("Matinale", saved.Name);
        Assert.NotEqual(0, saved.Id);

        var replaced = await clocks.SaveAsync(saved with { Slots = [Track(2), new(ClockSlotKind.Stop, "Stop", TimeSpan.Zero)] }, default);
        Assert.NotNull(replaced);
        var list = await clocks.ListAsync(default);
        var single = Assert.Single(list);
        Assert.Equal([ClockSlotKind.Track, ClockSlotKind.Stop], single.Slots.Select(slot => slot.Kind));
        Assert.Equal(TimeSpan.FromMinutes(2), single.Slots[0].Duration);

        Assert.True(await clocks.DeleteAsync(saved.Id, default));
        Assert.False(await clocks.DeleteAsync(saved.Id, default));
        Assert.Null(await clocks.SaveAsync(saved, default));
        Assert.Empty(await clocks.ListAsync(default));
    }

    [Fact]
    public async Task InvalidTemplatesAndDuplicateNamesAreRefused()
    {
        var clocks = new ClockRepository(await CreateDatabaseAsync());
        await clocks.SaveAsync(new(0, "Soir", TimeSpan.FromHours(1), []), default);

        await Assert.ThrowsAsync<ArgumentException>(() => clocks.SaveAsync(new(0, "soir", TimeSpan.FromHours(1), []), default));
        await Assert.ThrowsAsync<ArgumentException>(() => clocks.SaveAsync(new(0, " ", TimeSpan.FromHours(1), []), default));
        await Assert.ThrowsAsync<ArgumentException>(() => clocks.SaveAsync(new(0, "Zéro", TimeSpan.Zero, []), default));
        await Assert.ThrowsAsync<ArgumentException>(() => clocks.SaveAsync(
            new(0, "Chro", TimeSpan.FromHours(1), [new(ClockSlotKind.Chronicle, "Chronique", TimeSpan.Zero)]), default));
        await Assert.ThrowsAsync<ArgumentException>(() => clocks.SaveAsync(
            new(0, "Vide", TimeSpan.FromHours(1), [new(ClockSlotKind.Track, "  ", TimeSpan.FromMinutes(3))]), default));
        Assert.Single(await clocks.ListAsync(default));
    }

    [Fact]
    public async Task ADeletedCategoryLeavesTheSlotWithoutCategory()
    {
        var database = await CreateDatabaseAsync();
        var categories = new CategoryRepository(database);
        long rock = await categories.AddAsync("Rock", null, null, default);
        var clocks = new ClockRepository(database);
        await clocks.SaveAsync(new(0, "Rock", TimeSpan.FromHours(1), [Track(3, rock)]), default);
        Assert.Equal(rock, (await clocks.ListAsync(default))[0].Slots[0].CategoryId);

        await categories.DeleteAsync(rock, default);

        Assert.Null((await clocks.ListAsync(default))[0].Slots[0].CategoryId);
    }

    [Fact]
    public async Task FirstOpeningSeedsTwoTemplatesOnlyOnce()
    {
        var database = await CreateDatabaseAsync();
        var model = NewModel(database);
        await model.LoadAsync();
        Assert.Equal(2, model.Templates.Count);
        Assert.NotNull(model.Selected);

        foreach (var template in model.Templates)
            await new ClockRepository(database).DeleteAsync(template.Id, default);
        var again = NewModel(database);
        await again.LoadAsync();
        Assert.Empty(again.Templates);
    }

    [Fact]
    public async Task GeneratingCreatesABlankRundownWithToBePickedLinesAndLeavesTheTemplateAlone()
    {
        var database = await CreateDatabaseAsync();
        var categories = new CategoryRepository(database);
        long rock = await categories.AddAsync("Rock", null, null, default);
        var clocks = new ClockRepository(database);
        await clocks.SaveAsync(new(0, "Test", TimeSpan.FromHours(1), [
            new(ClockSlotKind.Jingle, "Jingle", TimeSpan.FromSeconds(15)),
            Track(3.5, rock),
            new(ClockSlotKind.Chronicle, "Chronique", TimeSpan.FromMinutes(4)),
            new(ClockSlotKind.Stop, "Arrêt", TimeSpan.Zero)]), default);
        var model = NewModel(database);
        await model.LoadAsync();
        model.Selected = model.Templates.Single(t => t.Name == "Test");

        await model.GenerateAsync();

        var rundowns = new RundownRepository(database, TimeProvider.System);
        var created = Assert.Single(await rundowns.ListAsync(default), info => info.Name.StartsWith("Test", StringComparison.Ordinal));
        Assert.Equal(new DateOnly(2026, 12, 20), created.AirDate);
        var items = await rundowns.ListItemsAsync(created.Id, default);
        Assert.Equal([RundownItemKind.Note, RundownItemKind.Note, RundownItemKind.Microphone, RundownItemKind.Stop], items.Select(i => i.Kind));
        Assert.All(items, item => Assert.Null(item.MediaId));
        Assert.Equal(TimeSpan.FromMinutes(4), items[2].Duration);
        Assert.Contains("Titre [Rock]", items[1].Title);
        Assert.Contains("3:30", items[1].Title);
        Assert.Single(await clocks.ListAsync(default), t => t.Name == "Test");
    }

    [Fact]
    public async Task GeneratingWithFillPicksValidPresentTitlesOfTheCategoryAndReportsTheRest()
    {
        var database = await CreateDatabaseAsync();
        var categories = new CategoryRepository(database);
        long music = await categories.AddAsync("Musique test", null, null, default);
        long rock = await categories.AddAsync("Rock", music, null, default);
        long other = await categories.AddAsync("Autre", null, null, default);
        var media = new MediaRepository(database);
        string File(string name)
        {
            string path = Path.Combine(directory.FullName, name);
            System.IO.File.WriteAllText(path, "");
            return path;
        }
        MediaItem Item(string path, string artist, long category) =>
            new(0, path, Path.GetFileNameWithoutExtension(path), artist, null, null, null, TimeSpan.FromMinutes(3).Ticks, category);
        await media.AddNewBatchAsync([
            Item(File("a.wav"), "A", rock),
            Item(File("b.wav"), "B", rock),
            Item(Path.Combine(directory.FullName, "missing.wav"), "C", rock),
            Item(File("expired.wav"), "D", rock),
            Item(File("other.wav"), "E", other)], default);
        var library = await media.ListAsync(default);
        await media.SaveValidityAsync(library.Single(m => m.Title == "expired").Id, new(null, new DateOnly(2026, 12, 19)), default);
        var clocks = new ClockRepository(database);
        await clocks.SaveAsync(new(0, "Auto", TimeSpan.FromHours(1), [
            Track(3, music), Track(3, music), new(ClockSlotKind.Jingle, "Jingle", TimeSpan.FromSeconds(15))]), default);
        var model = NewModel(database, fill: true);
        await model.LoadAsync();
        model.Selected = model.Templates.Single(t => t.Name == "Auto");
        Assert.True(model.FillPlaylist);

        await model.GenerateAsync();

        var rundowns = new RundownRepository(database, TimeProvider.System);
        var created = Assert.Single(await rundowns.ListAsync(default), info => info.Name.StartsWith("Auto", StringComparison.Ordinal));
        var items = await rundowns.ListItemsAsync(created.Id, default);
        Assert.Equal([RundownItemKind.Track, RundownItemKind.Track, RundownItemKind.Note], items.Select(i => i.Kind));
        Assert.Equal(["a", "b"], items.Take(2).Select(i => i.Title).Order());
        Assert.Equal(TimeSpan.FromMinutes(3), items[0].Duration);
        Assert.Contains(string.Format(ClockText.FillReport, 2, 1), model.Status);
    }

    [Fact]
    public async Task GeneratingWithoutFillKeepsEveryMusicalSlotToBePicked()
    {
        var database = await CreateDatabaseAsync();
        var categories = new CategoryRepository(database);
        long rock = await categories.AddAsync("Rock", null, null, default);
        string path = Path.Combine(directory.FullName, "a.wav");
        File.WriteAllText(path, "");
        await new MediaRepository(database).AddNewBatchAsync(
            [new(0, path, "a", "A", null, null, null, TimeSpan.FromMinutes(3).Ticks, rock)], default);
        await new ClockRepository(database).SaveAsync(new(0, "Manuel", TimeSpan.FromHours(1), [Track(3, rock)]), default);
        var model = NewModel(database, fill: true);
        await model.LoadAsync();
        model.Selected = model.Templates.Single(t => t.Name == "Manuel");
        model.FillPlaylist = false;

        await model.GenerateAsync();

        var rundowns = new RundownRepository(database, TimeProvider.System);
        var created = Assert.Single(await rundowns.ListAsync(default), info => info.Name.StartsWith("Manuel", StringComparison.Ordinal));
        Assert.Equal(RundownItemKind.Note, Assert.Single(await rundowns.ListItemsAsync(created.Id, default)).Kind);
    }

    [Fact]
    public async Task PlaylistRulesAreSavedAndAnUnreadableSettingFallsBackToTheDefaults()
    {
        var database = await CreateDatabaseAsync();
        var settings = new SettingRepository(database);
        var filler = new PlaylistFiller(new MediaRepository(database), null, settings, new FixedClock());
        Assert.Equal(PlaylistRules.Default, await filler.LoadRulesAsync(default));

        var rules = new PlaylistRules(TimeSpan.FromMinutes(90), TimeSpan.FromMinutes(20));
        await filler.SaveRulesAsync(rules, default);
        Assert.Equal(rules, await filler.LoadRulesAsync(default));

        await settings.SetAsync(PlaylistFiller.RulesKey, "{\"TitleRestMinutes\":-5,\"ArtistSeparationMinutes\":10}", default);
        Assert.Equal(PlaylistRules.Default, await filler.LoadRulesAsync(default));
        await Assert.ThrowsAsync<ArgumentException>(() => filler.SaveRulesAsync(new(TimeSpan.FromDays(4), TimeSpan.Zero), default));
    }

    [Fact]
    public void FillReportMentionsRelaxedSlotsOnlyWhenThereAreSome()
    {
        var candidate = new PlaylistCandidate(1, 1, "m1", "a", TimeSpan.FromMinutes(3));
        PlaylistChoice Choice(PlaylistRelaxation relaxation, bool filled) =>
            new(new(0, filled ? candidate : null, relaxation, filled ? null : PlaylistGap.NoMedia), null);

        string plain = ClockTemplatesViewModel.FillReport([Choice(PlaylistRelaxation.None, true), Choice(PlaylistRelaxation.None, false)]);
        Assert.Equal(string.Format(ClockText.FillReport, 1, 1), plain);
        string relaxed = ClockTemplatesViewModel.FillReport([Choice(PlaylistRelaxation.TitleRest, true)]);
        Assert.Contains(string.Format(ClockText.FillRelaxed, 1), relaxed);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now => new(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(1));
    }

    private ClockTemplatesViewModel NewModel(StudioDatabase database, bool fill) =>
        new(new ClockRepository(database), new RundownRepository(database, TimeProvider.System), new CategoryRepository(database),
            new SettingRepository(database), new DateOnly(2026, 12, 20), _ => true,
            fill ? new PlaylistFiller(new MediaRepository(database), new AsRunRepository(database), new SettingRepository(database),
                new FixedClock(), new Random(3)) : null);

    private ClockTemplatesViewModel NewModel(StudioDatabase database) =>
        new(new ClockRepository(database), new RundownRepository(database, TimeProvider.System), new CategoryRepository(database),
            new SettingRepository(database), new DateOnly(2026, 12, 20), _ => true);

    public void Dispose()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        try { directory.Delete(true); }
        catch (IOException) { }
    }
}

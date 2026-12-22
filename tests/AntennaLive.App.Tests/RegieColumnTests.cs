using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RegieColumnTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private sealed record Studio(RegieColumnModel Model, SettingRepository Settings, MediaNoteRepository Notes,
        MediaRepository Media, ManualTime Time, StudioDatabase Database);

    private async Task<Studio> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        var notes = new MediaNoteRepository(database);
        var time = new ManualTime();
        return new(new RegieColumnModel(settings, notes, time), settings, notes, new MediaRepository(database), time, database);
    }

    private static async Task<long> AddMediaAsync(MediaRepository media, string title)
    {
        await media.SaveBatchAsync([new(0, $"C:\\audio\\{title}.wav", title, "Radio", null, null, null,
            TimeSpan.FromSeconds(8).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    // Simule une panne d'écriture sans toucher au code testé : la table des notes disparaît puis revient.
    private void Rename(string from, string to)
    {
        using var connection = new SqliteConnection($"Data Source={Path.Combine(directory.FullName, "studio.db")};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"ALTER TABLE {from} RENAME TO {to}";
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task ControlRoomMessageShowsWithItsSeenButtonThenLeaves()
    {
        var studio = await OpenAsync();
        var model = studio.Model;
        var message = new OnAirDeskRegieMessage("m1", "order", "Conclus", true, "Paul",
            new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero), 10_000, false);
        var regie = new RegieSnapshot(OnAirDeskRegieStatus.Connected, message, true, false, [new("station", "Radio Test")]);

        model.ShowRegie(regie);
        Assert.True(model.HasMessage);
        Assert.True(model.IsUrgent);
        Assert.True(model.CanAcknowledge);
        Assert.Equal("Conclus", model.MessageText);
        Assert.StartsWith("URGENT · Ordre · Paul · ", model.MessageHeader);
        Assert.Equal(["Radio Test"], model.Liners);

        model.ShowRegie(regie with { SeenPending = true });
        Assert.False(model.CanAcknowledge);
        model.ShowRegie(regie with { Message = message with { Seen = true } });
        Assert.Equal("Vu ✓", model.SeenLabel);
        Assert.False(model.CanAcknowledge);
        model.ShowRegie(regie with { SeenAllowed = false });
        Assert.False(model.ShowSeenButton);

        model.ShowRegie(RegieSnapshot.Empty with { Status = OnAirDeskRegieStatus.Offline });
        Assert.False(model.HasMessage);
        Assert.False(model.HasLiners);
        Assert.Equal("Régie injoignable.", model.RegieStatus);
    }

    [Fact]
    public async Task SequenceShowsRemainingThenOverrunAndHidesWhenNothingPlays()
    {
        var studio = await OpenAsync();
        studio.Model.ShowSequence(SequenceTiming.Sequence(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(50)));
        Assert.True(studio.Model.HasSequence);
        Assert.Equal("reste 02:30", studio.Model.SequenceText);

        studio.Model.ShowSequence(SequenceTiming.Sequence(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(10 + 190)));
        Assert.True(studio.Model.IsSequenceSoon);

        studio.Model.ShowSequence(SequenceTiming.Sequence(TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(215)));
        Assert.True(studio.Model.IsSequenceOver);
        Assert.Equal("+00:15", studio.Model.SequenceText);

        studio.Model.ShowSequence(null);
        Assert.False(studio.Model.HasSequence);
    }

    [Fact]
    public async Task EndBlockShowsBalanceAndIsHiddenWithoutTarget()
    {
        var studio = await OpenAsync();
        var now = new DateTimeOffset(2026, 12, 20, 11, 0, 0, TimeSpan.Zero);
        studio.Model.ShowEnd(SequenceTiming.Backtime(now.AddMinutes(30), now, now.AddMinutes(33), TimeSpan.FromMinutes(4)));
        Assert.True(studio.Model.HasEnd);
        Assert.Equal("Fin 11:30", studio.Model.EndLabel);
        Assert.Equal("reste 30:00", studio.Model.EndText);
        Assert.Equal("à couper 03:00 · couper les lignes marquées suffit", studio.Model.BalanceText);
        Assert.True(studio.Model.IsBalanceSoon);

        studio.Model.ShowEnd(null);
        Assert.False(studio.Model.HasEnd);
        Assert.Equal("", studio.Model.BalanceText);
    }

    public void Dispose() => TryDelete(directory);

    private static void TryDelete(DirectoryInfo directory)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                directory.Delete(true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
        }
    }

    [Fact]
    public async Task ChronoDisplaysElapsedTimeAndTheStartPauseLabel()
    {
        var studio = await OpenAsync();
        var model = studio.Model;
        Assert.Equal("00:00", model.ChronoText);

        model.StartPause();
        studio.Time.Advance(65);
        model.Refresh();
        Assert.Equal("01:05", model.ChronoText);
        Assert.Equal(RegieText.Pause, model.StartPauseLabel);

        model.StartPause();
        Assert.Equal(RegieText.Start, model.StartPauseLabel);
        model.Reset();
        Assert.Equal("00:00", model.ChronoText);
    }

    [Fact]
    public async Task TimerShowsRemainingTimeThenNegativeOverrun()
    {
        var studio = await OpenAsync();
        var model = studio.Model;
        Assert.True(model.SetTimerMinutes(1));
        model.StartPause();

        studio.Time.Advance(50.5);
        model.Refresh();
        Assert.Equal("00:10", model.ChronoText);
        Assert.True(model.IsWarning);
        Assert.False(model.IsOverrun);

        studio.Time.Advance(9.5);
        model.Refresh();
        Assert.Equal("00:00", model.ChronoText);
        Assert.True(model.IsOverrun);

        studio.Time.Advance(3);
        model.Refresh();
        Assert.Equal("-00:03", model.ChronoText);
        Assert.False(model.IsWarning);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("181")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-5")]
    public async Task CustomTimerRefusesAnInvalidDuration(string text)
    {
        var model = (await OpenAsync()).Model;
        model.CustomMinutes = text;
        model.CustomTimerCommand.Execute(null);
        Assert.Equal(RegieText.TimerInvalid, model.ChronoStatus);
        Assert.Equal(RegieText.Stopwatch, model.ChronoLabel);
    }

    [Fact]
    public async Task CustomTimerAcceptsMinutes()
    {
        var model = (await OpenAsync()).Model;
        model.CustomMinutes = "12";
        model.CustomTimerCommand.Execute(null);
        Assert.Equal("12:00", model.ChronoText);
        Assert.Equal("", model.ChronoStatus);
    }

    [Fact]
    public async Task ShowNotesAreSavedAfterTheTypingPauseAndReloaded()
    {
        var studio = await OpenAsync();
        studio.Model.ShowNotes = "Lancer la pub à 10h";

        studio.Time.Advance(0.5);
        studio.Model.Refresh();
        Assert.Null(await studio.Settings.GetAsync(RegieColumnModel.NotesKey, default));

        studio.Time.Advance(0.6);
        studio.Model.Refresh();
        await studio.Model.FlushAsync(default);

        var reopened = new RegieColumnModel(studio.Settings, studio.Notes, studio.Time);
        Assert.True(await reopened.LoadAsync(default));
        Assert.Equal("Lancer la pub à 10h", reopened.ShowNotes);
    }

    [Fact]
    public async Task LoadingNotesDoesNotMarkThemAsEdited()
    {
        var studio = await OpenAsync();
        await studio.Settings.SetAsync(RegieColumnModel.NotesKey, "\"Invité : Marie\"", default);

        Assert.True(await studio.Model.LoadAsync(default));
        studio.Time.Advance(5);
        studio.Model.Refresh();

        Assert.Equal("Invité : Marie", studio.Model.ShowNotes);
        Assert.False(studio.Model.HasSaveError);
    }

    [Fact]
    public async Task UnreadableSavedNotesAreReportedAndNotOverwritten()
    {
        var studio = await OpenAsync();
        await studio.Settings.SetAsync(RegieColumnModel.NotesKey, "123", default);

        Assert.False(await studio.Model.LoadAsync(default));
        studio.Time.Advance(5);
        studio.Model.Refresh();

        Assert.Equal("", studio.Model.ShowNotes);
        Assert.Equal("123", await studio.Settings.GetAsync(RegieColumnModel.NotesKey, default));
    }

    [Fact]
    public async Task ShowNotesAreClippedToTheMaximumLength()
    {
        var model = (await OpenAsync()).Model;
        model.ShowNotes = new string('x', RegieColumnModel.NotesMaxLength + 50);
        Assert.Equal(RegieColumnModel.NotesMaxLength, model.ShowNotes.Length);
    }

    [Fact]
    public async Task TitleNoteFollowsTheLastTitleLaunched()
    {
        var studio = await OpenAsync();
        long first = await AddMediaAsync(studio.Media, "Premier");
        long second = await AddMediaAsync(studio.Media, "Second");
        await studio.Notes.SaveAsync(first, "Prononcer Œdipe", default);

        await studio.Model.SetCurrentTitleAsync(first, "Premier", "Radio", default);
        Assert.True(studio.Model.HasTitle);
        Assert.Equal("Radio · Premier", studio.Model.CurrentTitle);
        Assert.Equal("Prononcer Œdipe", studio.Model.TitleNote);

        await studio.Model.SetCurrentTitleAsync(second, "Second", null, default);
        Assert.Equal("Second", studio.Model.CurrentTitle);
        Assert.Equal("", studio.Model.TitleNote);
    }

    [Fact]
    public async Task EditedTitleNoteIsWrittenBeforeSwitchingToTheNextTitle()
    {
        var studio = await OpenAsync();
        long first = await AddMediaAsync(studio.Media, "Premier");
        long second = await AddMediaAsync(studio.Media, "Second");
        await studio.Model.SetCurrentTitleAsync(first, "Premier", null, default);

        studio.Model.TitleNote = "Sorti en 1984";
        await studio.Model.SetCurrentTitleAsync(second, "Second", null, default);

        Assert.Equal("Sorti en 1984", await studio.Notes.GetAsync(first, default));
        Assert.Equal("", studio.Model.TitleNote);
    }

    [Fact]
    public async Task TitleNoteCannotBeEditedWithoutATitle()
    {
        var model = (await OpenAsync()).Model;
        Assert.False(model.HasTitle);
        model.TitleNote = "ignorée";
        Assert.Equal("", model.TitleNote);
    }

    [Fact]
    public async Task ReplayingTheSameTitleKeepsTheNoteBeingTyped()
    {
        var studio = await OpenAsync();
        long id = await AddMediaAsync(studio.Media, "Premier");
        await studio.Model.SetCurrentTitleAsync(id, "Premier", null, default);
        studio.Model.TitleNote = "en cours de saisie";

        await studio.Model.SetCurrentTitleAsync(id, "Premier", null, default);

        Assert.Equal("en cours de saisie", studio.Model.TitleNote);
    }

    [Fact]
    public async Task WriteFailureIsReportedThenRetriedAfterThePause()
    {
        var studio = await OpenAsync();
        long id = await AddMediaAsync(studio.Media, "Premier");
        await studio.Model.SetCurrentTitleAsync(id, "Premier", null, default);
        Rename("media_note", "media_note_off");

        studio.Model.TitleNote = "note";
        await studio.Model.FlushAsync(default);
        Assert.True(studio.Model.HasSaveError);
        Assert.Equal(RegieText.SaveFailed, studio.Model.SaveStatus);

        Rename("media_note_off", "media_note");
        studio.Time.Advance(1.1);
        studio.Model.Refresh();
        await studio.Model.FlushAsync(default);

        Assert.False(studio.Model.HasSaveError);
        Assert.Equal("note", await studio.Notes.GetAsync(id, default));
    }

    [Fact]
    public async Task MediaNoteIsRemovedWhenTextIsEmpty()
    {
        var studio = await OpenAsync();
        long id = await AddMediaAsync(studio.Media, "Premier");

        Assert.True(await studio.Notes.SaveAsync(id, "  Anecdote  ", default));
        Assert.Equal("Anecdote", await studio.Notes.GetAsync(id, default));
        Assert.True(await studio.Notes.SaveAsync(id, "   ", default));
        Assert.Null(await studio.Notes.GetAsync(id, default));
        Assert.False(await studio.Notes.SaveAsync(id + 99, "orpheline", default));
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AntennaLive.Audio;
using AntennaLive.Core;
using Xunit;
using Session = AntennaLive.App.Tests.RundownFileWindowChecks.Session;

namespace AntennaLive.App.Tests;

/// <summary>
/// Heures fixes dans la vraie fenêtre, en temps réel (CON-14, CON-15). Appelé par <see cref="RundownWindowTests"/> : WPF
/// n'accepte qu'une application par processus.
/// </summary>
internal static class FixedTimeWindowChecks
{
    public static async Task VerifyHardAsync(Action<Window> hide)
    {
        await VerifyHardCutsAndSkipsAsync(hide);
        await VerifyHardStartsAfterSpeechAsync(hide);
        await VerifyHardWaitsInAutoAsync(hide);
    }

    public static async Task VerifySoftAndManualAsync(Action<Window> hide)
    {
        await VerifySoftWaitsForTheEndAsync(hide);
        await VerifySoftStartsEarlyAsync(hide);
        await VerifyManualOnlyWarnsAsync(hide);
        await VerifyPanicAndPastHoursAsync(hide);
    }

    private static async Task<(FaderStudio, Session)> OpenAsync(Action<Window> hide, RundownMode mode, params (string, double)[] tracks)
    {
        var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        var session = await Session.StartAsync(hide, studio, mode);
        foreach (var (title, seconds) in tracks)
            await session.AddTrackAsync(title, seconds);
        return (studio, session);
    }

    /// <summary>Cale une ligne par le bouton, à une seconde entière située au moins <paramref name="seconds"/> plus loin.</summary>
    private static DateTimeOffset Fix(Session session, RundownRow row, double seconds, FixedTimeMode mode)
    {
        var wanted = DateTimeOffset.Now.AddSeconds(seconds + 1);
        var at = new DateTimeOffset(wanted.Year, wanted.Month, wanted.Day, wanted.Hour, wanted.Minute, wanted.Second, wanted.Offset);
        session.Find<DataGrid>("RundownList").SelectedItem = row;
        session.Window.AskFixedTime = _ => new(new FixedTime(TimeOnly.FromDateTime(at.DateTime), mode));
        Assert.True(session.Find<Button>("RundownFixed").IsEnabled);
        session.Click("RundownFixed");
        return at;
    }

    private static FixedTimeView Counter(Session session) =>
        ((StudioBannerModel)session.Find<StudioBanner>("Banner").DataContext).FixedTime;

    private static void AssertOnTime(DateTimeOffset at, RundownRow row)
    {
        // L'heure notée est celle du relevé de la fenêtre : elle suit le départ réel, jamais l'inverse.
        Assert.InRange((row.StartedAt!.Value - at).TotalSeconds, -.05, 1);
    }

    private static async Task VerifyHardCutsAndSkipsAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Assisted,
            ("En cours", 20), ("Sauté 1", 5), ("Sauté 2", 5), ("Flash", 1), ("Suite", 3));
        await using var _ = studio;
        Guid[] ids;
        await using (session)
        {
            var rows = session.Rows;
            await Session.ReadyAsync(rows[0]);
            session.Click("StartRundownButton");
            await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "premier titre lancé");
            var at = Fix(session, rows[3], 2, FixedTimeMode.Hard);
            Assert.StartsWith("FIXE ", rows[3].Badge);
            Assert.Equal([RundownText.WillSkip, RundownText.WillSkip], rows[1..3].Select(row => row.Estimate));
            Assert.Equal(at.ToString("HH:mm:ss"), rows[3].Estimate);
            var counter = Counter(session);
            Assert.True(counter.IsVisible);
            Assert.EndsWith("de trop", counter.Drift);

            // La ligne porte sa couleur : elle ne doit plus être masquée par celle du tableau.
            var list = session.Find<DataGrid>("RundownList");
            list.UpdateLayout();
            var container = (DataGridRow)list.ItemContainerGenerator.ContainerFromItem(rows[3]);
            Assert.Equal(((SolidColorBrush)session.Window.FindResource("RowFixedBrush")).Color, ((SolidColorBrush)container.Background).Color);

            await FaderStudio.UntilAsync(() => rows[3].StartedAt is not null, "flash à l'heure");
            AssertOnTime(at, rows[3]);
            Assert.Equal([true, true, true, false], rows[..4].Select(row => row.IsPlayed));
            Assert.Equal([RundownText.BadgeSkipped, RundownText.BadgeSkipped], rows[1..3].Select(row => row.Badge));
            Assert.All(rows[1..3], row => Assert.Null(row.StartedAt));
            await studio.WhenAsync(rows[3].Audio!.Deck == PlayerId.DeckA ? PlayerId.DeckB : PlayerId.DeckA, PlayerState.Played);

            await FaderStudio.UntilAsync(() => rows[4].StartedAt is not null, "suite enchaînée après le flash");
            Assert.False(counter.IsVisible);

            // Rejouable : la copie passe à son rang, sans heure.
            session.Window.DropRundownRow(rows[1], int.MaxValue);
            var replay = session.Rows[^1];
            Assert.Equal(("Sauté 1", false, null), (replay.Title, replay.IsPlayed, replay.Fixed));
            ids = [.. session.Rows.Select(row => row.Id)];
        }

        await using var restarted = await Session.StartAsync(hide, studio, RundownMode.Manual, online: false);
        Assert.Equal(ids, restarted.Rows.Select(row => row.Id));
        Assert.Equal([false, true, true, false, false, false], restarted.Rows.Select(row => row.IsSkipped));
        Assert.Equal(FixedTimeMode.Hard, restarted.Rows[3].Fixed!.Value.Mode);
    }

    private static async Task VerifyHardStartsAfterSpeechAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Assisted, ("Titre", 1));
        await using var _ = studio;
        await using var __ = session;
        session.Window.AskRundownItem = (_, _) => ("Parole", TimeSpan.FromMinutes(1));
        session.Click("RundownAddMicrophone");
        await session.AddTrackAsync("Flash", 1);
        var rows = session.Rows;
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "titre lancé");
        var at = Fix(session, rows[2], 2, FixedTimeMode.Hard);
        await studio.WhenAsync(PlayerId.DeckA, PlayerState.Played);
        Assert.Null(rows[2].StartedAt);
        await FaderStudio.UntilAsync(() => rows[2].StartedAt is not null, "flash malgré la ligne Micro");
        AssertOnTime(at, rows[2]);
        Assert.Equal(rows[2].StartedAt, rows[1].StartedAt); // La prise de parole a eu lieu : passée, pas sautée.
    }

    private static async Task VerifyHardWaitsInAutoAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Manual, ("Flash", 1), ("Suite", 2));
        await using var _ = studio;
        await using var __ = session;
        var rows = session.Rows;
        await Session.ReadyAsync(rows[0]);
        var at = Fix(session, rows[0], 2, FixedTimeMode.Hard);
        await Session.ReadyAsync(rows[0]);
        session.Find<ComboBox>("RundownModePicker").SelectedIndex = (int)RundownMode.Auto;
        await Task.Delay(500); // Rien ne doit partir en avance : il n'y a pas d'état à attendre.
        Assert.Null(rows[0].StartedAt);
        Assert.EndsWith("à combler", Counter(session).Drift);
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "flash à l'heure en Auto");
        AssertOnTime(at, rows[0]);
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "suite en Auto");
    }

    private static async Task VerifySoftWaitsForTheEndAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Assisted, ("En cours", 5), ("Sauté", 2), ("Pub", 1));
        await using var _ = studio;
        await using var __ = session;
        var rows = session.Rows;
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "premier titre lancé");
        var at = Fix(session, rows[2], 1, FixedTimeMode.Soft);
        await FaderStudio.UntilAsync(() => DateTimeOffset.Now > at.AddSeconds(.5), "heure passée");
        Assert.True(studio.IsPlaying(PlayerId.DeckA));
        Assert.Null(rows[2].StartedAt);
        Assert.Equal(BannerText.FixedWaiting, Counter(session).Drift);
        await FaderStudio.UntilAsync(() => rows[2].StartedAt is not null, "pub à la fin du titre");
        Assert.Equal((true, true), (rows[1].IsSkipped, rows[0].IsPlayed));
        Assert.True(rows[2].StartedAt - rows[0].StartedAt > TimeSpan.FromSeconds(4.5));
    }

    private static async Task VerifySoftStartsEarlyAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Assisted, ("Titre", 1), ("Pub", 1));
        await using var _ = studio;
        await using var __ = session;
        var rows = session.Rows;
        Fix(session, rows[1], 600, FixedTimeMode.Soft);
        await Session.ReadyAsync(rows[0]);
        await Session.ReadyAsync(rows[1]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "pub en avance, sans blanc");
    }

    private static async Task VerifyManualOnlyWarnsAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Manual, ("En cours", 20), ("Suivant", 2), ("Flash", 1));
        await using var _ = studio;
        await using var __ = session;
        var rows = session.Rows;
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "titre lancé");
        var at = Fix(session, rows[2], 1, FixedTimeMode.Hard);
        await FaderStudio.UntilAsync(() => DateTimeOffset.Now > at.AddSeconds(1), "heure passée");
        Assert.True(studio.IsPlaying(PlayerId.DeckA));
        Assert.Null(rows[2].StartedAt);
        Assert.Equal(RundownRowState.Next, rows[1].State); // L'ordre reste celui de l'animateur.
        Assert.Equal((BannerText.FixedWaiting, RundownAlertLevel.Red), (Counter(session).Drift, Counter(session).CountdownLevel));

        // Retirer l'heure éteint l'alerte.
        session.Find<DataGrid>("RundownList").SelectedItem = rows[2];
        session.Window.AskFixedTime = _ => new(null);
        session.Click("RundownFixed");
        Assert.False(Counter(session).IsVisible);
        Assert.Equal("", rows[2].Badge);
    }

    /// <summary>Panique : plus de départ automatique. Puis une heure passée avant la relance ne saute rien de plus.</summary>
    private static async Task VerifyPanicAndPastHoursAsync(Action<Window> hide)
    {
        var (studio, session) = await OpenAsync(hide, RundownMode.Assisted, ("En cours", 20), ("Suivant", 2), ("Flash", 1));
        await using var _ = studio;
        await using var __ = session;
        var rows = session.Rows;
        Fix(session, rows[2], -60, FixedTimeMode.Hard); // Déjà passée avant le premier départ : garde son rang.
        await Session.ReadyAsync(rows[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "titre lancé");
        await Task.Delay(300);
        Assert.Equal((RundownRowState.Next, RundownRowState.Queued), (rows[1].State, rows[2].State));
        Assert.False(Counter(session).IsVisible);

        var at = Fix(session, rows[2], 1, FixedTimeMode.Hard);
        await Session.ReadyAsync(rows[2]);
        await ((StudioBannerModel)session.Find<StudioBanner>("Banner").DataContext).Panic.TriggerAsync();
        await FaderStudio.UntilAsync(() => DateTimeOffset.Now > at.AddSeconds(1), "heure passée pendant la panique");
        Assert.Null(rows[2].StartedAt);
        Assert.False(studio.IsPlaying(PlayerId.DeckA) || studio.IsPlaying(PlayerId.DeckB));
    }
}

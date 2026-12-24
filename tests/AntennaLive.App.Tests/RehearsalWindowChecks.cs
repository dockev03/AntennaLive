using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>
/// Répétition dans la vraie fenêtre (CON-26, ADR-66) : on déroule le conducteur avec le vrai son, et ni le journal de
/// diffusion, ni OnAir-Desk, ni le conducteur enregistré n'en gardent la trace. Appelé par <see cref="RundownWindowTests"/> :
/// WPF n'accepte qu'une application par processus.
/// </summary>
internal static class RehearsalWindowChecks
{
    public static async Task VerifyAsync(Action<Window> hide)
    {
        await using var studio = new FaderStudio();
        await studio.StartAsync(online: false);
        var journal = new AsRunRepository(studio.Database);
        using var service = new AsRunService(studio.Players, journal, NullLogger<AsRunService>.Instance);
        await service.StartAsync(default);
        var clock = new RehearsalClock(new LocalClock());
        await using var session = await RundownFileWindowChecks.Session.StartAsync(hide, studio, RundownMode.Assisted,
            clock: clock, asRun: journal, asRunService: service);
        var window = session.Window;
        var messages = new List<string>();
        var reports = new List<RehearsalReport>();
        window.NotifyRehearsal = messages.Add;
        window.ShowRehearsalReport = reports.Add;
        window.AskRehearsalStart = _ => TimeOnly.FromDateTime(DateTime.Now.AddHours(6));

        var protector = new SecretProtector();
        var preferences = new IntegrationPreferences(studio.Settings, protector);
        await preferences.SaveAsync(false, true, "https://desk.studio", "test-token", default);
        var webhookSettings = new WebhookPreferences(studio.Settings, protector);
        using var webhooks = new WebhookService(webhookSettings, TimeProvider.System, NullLogger<WebhookService>.Instance);
        var desk = new OnAirDeskSimulator();
        using var state = new OnAirDeskSync(preferences, TimeProvider.System, NullLogger<OnAirDeskSync>.Instance, desk);
        window.InitializeIntegrations(preferences, state, webhookSettings, webhooks);
        await state.SynchronizeAsync(default);
        int sent = desk.Sends;
        Assert.True(sent > 0);

        // Prise d'antenne : les départs sont marqués pour le portail (POR-05), et ne le sont plus une fois l'antenne rendue.
        var air = Assert.IsType<StudioBannerModel>(session.Find<StudioBanner>("Banner").DataContext).AzuraCastPanel;
        air.LiveExpected = true;
        Assert.True(studio.Players.Starts.OnAir);
        air.LiveExpected = false;
        Assert.False(studio.Players.Starts.OnAir);
        await state.SynchronizeAsync(default);
        sent = desk.Sends;

        await session.AddTrackAsync("T1", 1.5);
        await session.AddTrackAsync("T2", 1.5);
        Assert.True(await ((IRundownHost)window).FlushAsync());
        var info = Assert.Single(await session.Rundowns.ListAsync(default));

        // Répétition : le conducteur part avec le vrai son, depuis l'heure demandée.
        session.Click("RundownRehearsal");
        await FaderStudio.UntilAsync(() => window.IsRehearsing, "répétition commencée");
        Assert.Empty(messages);
        Assert.InRange(clock.Offset, TimeSpan.FromHours(5.9), TimeSpan.FromHours(6.1));
        Assert.True(studio.Players.Starts.Rehearsal);
        Assert.False(session.Find<System.Windows.Controls.Button>("RundownRehearsal").IsEnabled);

        var rows = session.Rows;
        Assert.All(rows, row => Assert.Null(row.StartedAt));
        await RundownFileWindowChecks.Session.ReadyAsync(rows[0]);
        await RundownFileWindowChecks.Session.ReadyAsync(rows[1]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => rows[0].StartedAt is not null, "T1 lancé en répétition");
        Assert.True((rows[0].StartedAt!.Value - clock.Now).Duration() < TimeSpan.FromSeconds(10)); // Heure simulée.
        await FaderStudio.UntilAsync(() => rows[1].StartedAt is not null, "T2 enchaîné");
        await state.SynchronizeAsync(default);
        await state.SynchronizeAsync(default);
        Assert.Equal(sent, desk.Sends); // Rien pour OnAir-Desk pendant la répétition.
        await FaderStudio.UntilAsync(() => !studio.IsPlaying(PlayerId.DeckA) && !studio.IsPlaying(PlayerId.DeckB), "fin de T2");
        await Task.Delay(700); // Le journal est vidé toutes les 250 ms.

        var wide = (DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
        Assert.Empty(await journal.ReadAsync(wide.Item1, wide.Item2, default));
        Assert.Equal(0, studio.Players.Starts.Dropped);
        var stored = await session.Rundowns.ListItemsAsync(info.Id, default);
        Assert.Equal(2, stored.Count);
        Assert.All(stored, item => Assert.Null(item.StartedAt)); // Le conducteur enregistré n'a pas bougé.

        // Fin : original rechargé, horloge et coupe-circuits rendus, compte rendu fourni.
        Assert.True(await window.EndRehearsalAsync());
        Assert.Empty(messages);
        Assert.False(window.IsRehearsing);
        Assert.False(studio.Players.Starts.Rehearsal);
        Assert.False(clock.IsShifted);
        Assert.True(session.Find<System.Windows.Controls.Button>("RundownRehearsal").IsEnabled);
        var report = Assert.Single(reports);
        Assert.Equal((2, 0, 0), (report.Played, report.Skipped, report.NotReached));
        Assert.Contains("T1", report.Lines[0].Title);
        Assert.Contains("T2", report.Lines[1].Title);
        Assert.All(session.Rows, row => Assert.Null(row.StartedAt));
        await state.SynchronizeAsync(default);
        Assert.True(desk.Sends > sent); // L'état courant est renvoyé en entier à la fin.

        // Le direct reprend sa trace dans le journal, et la répétition est refusée tant qu'un lecteur joue.
        var live = session.Rows;
        await RundownFileWindowChecks.Session.ReadyAsync(live[0]);
        session.Click("StartRundownButton");
        await FaderStudio.UntilAsync(() => live[0].StartedAt is not null, "T1 lancé pour de bon");
        Assert.False(await window.StartRehearsalAsync(new TimeOnly(10, 0)));
        Assert.Equal([RehearsalText.RefusedPlaying], messages);
        Assert.False(window.IsRehearsing);
        await Task.Delay(700);
        var entries = await journal.ReadAsync(wide.Item1, wide.Item2, default);
        Assert.NotEmpty(entries);
        Assert.Contains(entries, entry => entry.Title.Contains("T1"));
        Assert.All(entries, entry => Assert.Contains("T", entry.Title));
        foreach (var deck in new[] { PlayerId.DeckA, PlayerId.DeckB })
            studio.Players[deck].TryStop();
    }

    private sealed class LocalClock : IClock
    {
        public DateTimeOffset Now => DateTimeOffset.Now;
    }
}

using System.Globalization;
using System.Text;
using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Mode répétition (CON-26, ADR-66) : le conducteur se déroule comme en direct, avec les mêmes lecteurs, les mêmes sorties
/// et la console, mais rien n'en reste. Cinq coupe-circuits : journal de diffusion (départs marqués dans le rendu), copie
/// du conducteur (enregistrement automatique suspendu, original rechargé à la fin), envois OnAir-Desk, webhooks et titre
/// du direct (suspendus), prise d'antenne refusée. L'heure de départ décale l'horloge du conducteur.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan RehearsalIdleWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RehearsalSettle = TimeSpan.FromMilliseconds(300);
    private RehearsalClock? rehearsalClock;
    private bool rehearsing;
    private bool changingRehearsal;

    /// <summary>Remplacés par les tests : aucune boîte de dialogue ne s'ouvre alors.</summary>
    internal Func<TimeOnly, TimeOnly?> AskRehearsalStart { get; set; } = null!;
    internal Action<string> NotifyRehearsal { get; set; } = null!;
    internal Action<RehearsalReport> ShowRehearsalReport { get; set; } = null!;

    internal bool IsRehearsing => rehearsing;

    private void InitializeRehearsal()
    {
        rehearsalClock = rundownClock as RehearsalClock;
        AskRehearsalStart = ShowRehearsalStartDialog;
        NotifyRehearsal = message => MessageBox.Show(this, message, RehearsalText.StartTitle, MessageBoxButton.OK,
            MessageBoxImage.Information);
        ShowRehearsalReport = report => new RehearsalReportWindow(RehearsalReportText.Format(report)) { Owner = this }.Show();
        RundownRehearsal.IsEnabled = rundownStore is not null;
        bannerModel.Rehearsal.EndRequested = () => _ = EndRehearsalAsync();
        var air = bannerModel.AzuraCastPanel;
        air.TakeRefusal = () => rehearsing ? RehearsalText.AirRefused : null;
        air.ShowRefusal = message => NotifyRehearsal(message);
        estimatesTimer.Tick += (_, _) =>
        {
            if (rehearsing)
                bannerModel.Rehearsal.Text = ShowSimulatedTime();
        };
    }

    private string ShowSimulatedTime() =>
        string.Format(CultureInfo.CurrentCulture, RehearsalText.Banner, rundownClock.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture));

    private TimeOnly? ShowRehearsalStartDialog(TimeOnly now)
    {
        var dialog = new RehearsalStartDialog(now) { Owner = this };
        return dialog.ShowDialog() == true ? dialog.StartTime : null;
    }

    private async void RundownRehearsalClick(object sender, RoutedEventArgs e)
    {
        if (RehearsalRefusal() is { } refusal)
        {
            NotifyRehearsal(refusal);
            return;
        }
        var now = TimeOnly.FromDateTime(rundownClock.Now.DateTime);
        if (AskRehearsalStart(now) is { } start)
            await StartRehearsalAsync(start);
    }

    /// <summary>Raison pour laquelle la répétition ne peut pas commencer, nulle si elle le peut.</summary>
    private string? RehearsalRefusal(bool starting = false)
    {
        if (rehearsing || (changingRehearsal && !starting))
            return RehearsalText.RefusedBusy;
        if (rundownStore is null || rundownAutosave is null || openRundown is null)
            return RehearsalText.RefusedNoRundown;
        if (openingRundown)
            return RehearsalText.RefusedBusy;
        if (bannerModel.AzuraCastPanel.LiveExpected)
            return RehearsalText.RefusedOnAir;
        if (panic.Phase != PanicPhase.Idle)
            return RehearsalText.RefusedPanic;
        return RundownOnAir || AnyProgramPlaying() ? RehearsalText.RefusedPlaying : null;
    }

    private bool AnyProgramPlaying()
    {
        for (int i = 0; i < RoutingMatrix.PlayerCount; i++)
        {
            if ((PlayerId)i != PlayerId.Preview && players[(PlayerId)i].Snapshot.State is PlayerState.Playing or PlayerState.Ending)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Commence la répétition à <paramref name="start"/> (heure locale ; l'heure du poste si l'horloge n'est pas décalable).
    /// Les coupe-circuits se lèvent avant que le premier titre puisse partir ; au moindre échec, tout est remis.
    /// </summary>
    internal async Task<bool> StartRehearsalAsync(TimeOnly start)
    {
        if (RehearsalRefusal() is { } refusal)
        {
            NotifyRehearsal(refusal);
            return false;
        }
        changingRehearsal = true;
        try
        {
            if (!await rundownAutosave!.FlushAsync() ||
                await rundownStore!.LoadAsync(openRundown!.Id, lifetime.Token) is not { } document)
            {
                NotifyRehearsal(RehearsalText.RefusedFlush);
                return false;
            }
            if (RehearsalRefusal(starting: true) is { } changed) // Rien n'a dû bouger pendant l'attente.
            {
                NotifyRehearsal(changed);
                return false;
            }

            // Ordre : journal d'abord, car tout ce qui suit peut déjà faire partir un lecteur.
            players.Starts.Rehearsal = true;
            rundownAutosave.Held = true;
            if (studioSync is not null)
                studioSync.Suspended = true;
            if (webhooks is not null)
                webhooks.Suspended = true;
            rehearsing = true;
            var realNow = rundownClock.Now;
            rehearsalClock?.ShiftTo(RundownFixedTimes.Resolve(start, openRundown.AirDate, realNow, time.LocalTimeZone));
            foreach (var row in document.Rows)
            {
                // On répète depuis le début : aucun titre n'est déjà parti, aucun n'est déjà passé.
                row.StartedAt = null;
                row.IsPlayed = false;
            }
            ReplaceRundown(document);
            bannerModel.Rehearsal.Text = ShowSimulatedTime();
            bannerModel.Rehearsal.IsActive = true;
            RundownRehearsal.IsEnabled = false;
            RundownManage.IsEnabled = false;
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Warning("Répétition : démarrage en échec : {ErrorType}", error.GetType().Name);
            changingRehearsal = false;
            if (rehearsing)
                await EndRehearsalAsync();
            else
                NotifyRehearsal(RehearsalText.RefusedFlush);
            return false;
        }
        finally { changingRehearsal = false; }
    }

    /// <summary>
    /// Termine la répétition : arrête tous les lecteurs, attend le silence, recharge le conducteur d'origine, puis seulement
    /// lève les coupe-circuits. Reste en répétition (rien n'est levé) si un lecteur ne s'arrête pas ou si l'original ne se recharge pas.
    /// </summary>
    internal async Task<bool> EndRehearsalAsync()
    {
        if (!rehearsing || changingRehearsal)
            return false;
        changingRehearsal = true;
        try
        {
            var original = await rundownStore!.LoadAsync(openRundown!.Id, lifetime.Token);
            if (original is null)
            {
                NotifyRehearsal(RehearsalText.RestoreFailed);
                return false;
            }

            ObserveRundownStarts();
            if (!await StopProgramAsync())
            {
                NotifyRehearsal(RehearsalText.EndStuck);
                return false;
            }

            // Plus rien ne joue et rien n'est armé : de ce point à la levée du drapeau, aucune attente.
            ObserveRundownStarts();
            var report = BuildRehearsalReport();
            ReplaceRundown(original);
            players.Starts.Rehearsal = false;
            rehearsalClock?.Reset();
            rundownAutosave!.Held = false;
            if (studioSync is not null)
                studioSync.Suspended = false;
            if (webhooks is not null)
            {
                webhooks.Suspended = false;
                webhooks.MicChanged(micOnAir.State); // Le micro a pu changer pendant la répétition : vraie transition, s'il y en a une.
            }
            rehearsing = false;
            bannerModel.Rehearsal.IsActive = false;
            RundownRehearsal.IsEnabled = true;
            RundownManage.IsEnabled = rundownStore is not null;
            PublishStudioState();
            ShowRehearsalReport(report);
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Warning("Répétition : fin en échec : {ErrorType}", error.GetType().Name);
            NotifyRehearsal(RehearsalText.RestoreFailed);
            return false;
        }
        finally { changingRehearsal = false; }
    }

    /// <summary>Arrête tous les lecteurs du programme et attend qu'aucun ne joue, deux fois de suite à 300 ms d'écart.</summary>
    private async Task<bool> StopProgramAsync()
    {
        DisarmRundown();
        var deadline = DateTime.UtcNow + RehearsalIdleWait;
        int quiet = 0;
        while (quiet < 2)
        {
            if (AnyProgramPlaying())
            {
                quiet = 0;
                for (int i = 0; i < RoutingMatrix.PlayerCount; i++)
                {
                    if ((PlayerId)i != PlayerId.Preview)
                        players[(PlayerId)i].TryStop();
                }
            }
            else
                quiet++;
            if (DateTime.UtcNow >= deadline && quiet < 2)
                return false;
            await Task.Delay(RehearsalSettle, lifetime.Token);
        }
        return true;
    }

    private RehearsalReport BuildRehearsalReport()
    {
        var reference = rundownReference;
        var lines = rundownRows.Where(row => row.IsTrack && row != foreignRow)
            .Select(row => new RehearsalLine(row.Display.Title, row.StartedAt, reference?.PlannedStart(row.Id), row.Fixed, row.IsSkipped))
            .ToList();
        return RehearsalReport.Build(lines, rundownClock.Now, time.LocalTimeZone);
    }
}

/// <summary>Texte du compte rendu de répétition, avec les mêmes seuils d'écart que le bandeau (ADR-32).</summary>
internal static class RehearsalReportText
{
    public static string Format(RehearsalReport report)
    {
        var text = new StringBuilder();
        text.AppendLine(string.Format(CultureInfo.CurrentCulture, RehearsalText.ReportHeader, report.Played, report.Skipped,
            report.NotReached, report.Elapsed is { } elapsed ? RundownRow.FormatDuration(elapsed) : "-"));
        if (report.Played == 0)
            text.AppendLine(RehearsalText.ReportNone);
        text.AppendLine();
        foreach (var line in report.Lines)
        {
            if (line.Started is { } started)
            {
                text.Append(string.Format(CultureInfo.CurrentCulture, RehearsalText.ReportStarted,
                    started.ToString("HH:mm:ss", CultureInfo.InvariantCulture), line.Title));
                if (line.Drift is { } drift)
                    text.Append(string.Format(CultureInfo.CurrentCulture, RehearsalText.ReportDrift, Drift(drift)));
                if (line is { Fixed: { } wanted, FixedDrift: { } fixedDrift })
                    text.Append(string.Format(CultureInfo.CurrentCulture, RehearsalText.ReportFixed,
                        wanted.Time.ToString("HH:mm", CultureInfo.InvariantCulture), Drift(fixedDrift)));
            }
            else
                text.Append(string.Format(CultureInfo.CurrentCulture,
                    line.Skipped ? RehearsalText.ReportSkipped : RehearsalText.ReportNotReached, line.Title));
            text.AppendLine();
        }
        return text.ToString();
    }

    /// <summary>Moins d'une seconde : à l'heure ; sinon la durée et le sens.</summary>
    internal static string Drift(TimeSpan drift)
    {
        var size = drift.Duration();
        if (size < TimeSpan.FromSeconds(1))
            return RehearsalText.ReportOnTime;
        return string.Format(CultureInfo.CurrentCulture, drift > TimeSpan.Zero ? RehearsalText.ReportLate : RehearsalText.ReportAhead,
            RundownRow.FormatDuration(size));
    }
}

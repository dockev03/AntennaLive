using System.Windows;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Réponse de la saisie d'heure fixe ; <see cref="Value"/> est nulle si l'heure est retirée.</summary>
internal sealed record FixedTimeAnswer(FixedTime? Value);

/// <summary>
/// Heures fixes du conducteur (CON-14, CON-15, ADR-32). La fenêtre prépare l'élément calé et publie son échéance ; pour une
/// heure dure, c'est le rendu audio qui coupe et lance à l'instant voulu.
/// </summary>
public partial class MainWindow
{
    /// <summary>L'élément calé est décodé et publié ce temps avant son heure.</summary>
    private static readonly TimeSpan FixedLead = TimeSpan.FromMinutes(1);
    /// <summary>Plus près d'un départ que cela, changer de lecteur ferait courir un risque de retard.</summary>
    private static readonly TimeSpan FixedSafety = TimeSpan.FromSeconds(5);
    /// <summary>Au-delà, le bandeau n'affiche pas le compteur : conducteur préparé pour un autre jour.</summary>
    private static readonly TimeSpan FixedHorizon = TimeSpan.FromHours(12);

    private IReadOnlyList<FixedPoint> fixedPoints = [];
    private FixedForecast? fixedForecast;
    private RundownRow? fixedDue;
    private DateTimeOffset? fixedSince;
    private bool fixedArmed;
    private bool fixedPublished;

    /// <summary>Remplacée par les tests : aucune boîte de dialogue ne s'ouvre alors.</summary>
    internal Func<RundownRow, FixedTimeAnswer?> AskFixedTime { get; set; }

    private FixedTimeAnswer? ShowFixedTimeDialog(RundownRow row)
    {
        var dialog = new FixedTimeDialog(row.Display.Title, row.Fixed) { Owner = this };
        return dialog.ShowDialog() == true ? new(dialog.Value) : null;
    }

    private void RundownFixedClick(object sender, RoutedEventArgs e)
    {
        if (RundownList.SelectedItem is not RundownRow { IsTrack: true, IsPlayed: false, IsAdBreak: false } row || AskFixedTime(row) is not { } answer)
            return;
        ObserveRundownStarts(); // La lecture a pu avancer pendant la saisie.
        if (rundownRows.IndexOf(row) < rundownNext)
            return;
        RecordRundownUndo();
        row.Fixed = answer.Value;
        FinishRundownEdit(row);
    }

    /// <summary>Un titre vient de partir, ou Auto est activé : à partir de là, les heures qui tombent comptent.</summary>
    private void ArmFixedTimes()
    {
        fixedArmed = true;
        fixedSince ??= rundownClock.Now;
    }

    /// <summary>Sortie perdue ou panique : plus aucun départ à heure fixe avant une relance de l'animateur.</summary>
    private void DisarmFixedTimes()
    {
        fixedArmed = false;
        PublishFixed(null, default);
    }

    /// <summary>Autre conducteur : ses heures déjà passées ne doivent rien sauter.</summary>
    private void ForgetFixedTimes()
    {
        DisarmFixedTimes();
        fixedSince = null;
        fixedDue = null;
        fixedPoints = [];
    }

    private void UpdateFixedPoints()
    {
        var now = rundownClock.Now;
        fixedPoints = RundownFixedTimes.Points(rundownRows, rundownNext, openRundown?.AirDate, now, fixedSince, time.LocalTimeZone);
        // Un écran qui ne partira pas ne coupe rien et ne compte dans aucune prévision (POR-17).
        fixedPoints = [.. fixedPoints.Where(point => !AdBreakRefused(rundownRows, point.Index))];
        if (rundownMode != RundownMode.Manual)
            fixedPoints = [.. fixedPoints.Where(point => CanStartAtFixedTime(point, now) &&
                !(rundownRows[point.Index] is { IsPlayable: true } row && row.Media.Portal is { WindowEnd: { } end } &&
                    end <= (point.At > now ? point.At : now)))];
        RundownRow? due = null;
        foreach (var point in fixedPoints)
        {
            // L'écran en cours va à son terme ; l'heure due prend la suite à son dernier son (ADR-85).
            if (point.At <= now && !rundownRows[point.Index].Failed && !AdBreakContinues)
            {
                due = rundownRows[point.Index];
                break;
            }
        }
        if (due == fixedDue)
            return;
        fixedDue = due;
        // Le titre en cours peut finir pendant la préparation : la suite doit rester armée.
        if (due is not null && rundownArmed && rundownMode != RundownMode.Manual)
            rundownPreparingAfterEdit = true;
    }

    /// <summary>
    /// Vrai si ce titre est calé à une heure dure qui n'est pas encore là : lui seul ne part pas en avance. Un écran attend
    /// toujours son heure, souple ou stricte, même en Manuel (POR-17).
    /// </summary>
    private bool WaitsForHour(int index)
    {
        if (AdBreakTooEarly(index))
            return true;
        if (rundownMode == RundownMode.Manual)
            return false;
        foreach (var point in fixedPoints)
        {
            if (point.Index == index)
                return point.Mode == FixedTimeMode.Hard && point.At > rundownClock.Now;
        }
        return false;
    }

    private void RefreshFixedTimes()
    {
        UpdateFixedPoints();
        if (!fixedArmed || rundownMode == RundownMode.Manual || AdBreakContinues || panic.Phase != PanicPhase.Idle)
        {
            PublishFixed(null, default);
            return;
        }

        var now = rundownClock.Now;
        FixedPoint? hard = null;
        foreach (var point in fixedPoints)
        {
            var row = rundownRows[point.Index];
            if (row.Audio?.Failed == true)
                row.MarkFailed();
            if (row.Failed || point.At - now > FixedLead)
                continue; // Un fichier illisible ne coupe rien : le titre en cours vaut mieux qu'un blanc.
            if (point.Mode == FixedTimeMode.Hard && !(point.At >= hard?.At))
                hard = point;
            if (row.Audio is null && rundownPreparation is null)
                _ = PrepareRundownAsync(row, rundownSource?.Deck == PlayerId.DeckA ? PlayerId.DeckB : PlayerId.DeckA, lifetime.Token);
        }
        if (AdBreakOnAir)
            hard = null; // Préparée, mais elle attend la fin du dernier son.
        PublishFixed(hard is { } next ? rundownRows[next.Index].Audio : null, hard is { } target ? target.At - now : default);
    }

    private void PublishFixed(RundownAudio? audio, TimeSpan dueIn)
    {
        if (audio is null && !fixedPublished)
            return;
        fixedPublished = audio is not null;
        players.SetFixedLaunch(rundownSource, audio, dueIn);
    }

    /// <summary>
    /// Préparé en avance, l'élément calé peut se retrouver sur le lecteur du titre en cours : le préparer sur l'autre, sauf
    /// si un départ est trop proche.
    /// </summary>
    private void MoveFixedToFreeDeck(RundownRow next, PlayerSnapshot current)
    {
        if (!next.HasFixed || next.Audio is not { } audio || current.Remaining <= FixedSafety || rundownStartRequested)
            return;
        foreach (var point in fixedPoints)
        {
            if (rundownRows[point.Index] == next && (point.At - rundownClock.Now).Duration() <= FixedSafety)
                return;
        }
        audio.Cancel();
        if (!audio.Started)
            next.Audio = null;
    }

    /// <summary>Retire ce qui a été préparé en avance pour une ligne que l'animateur supprime.</summary>
    private void ReleaseFixed(RundownRow row)
    {
        if (!row.HasFixed)
            return;
        rundownPreparation?.Cancel();
        rundownPreparation = null;
        row.Audio?.Cancel();
        if (row.Audio?.Started != true)
            row.Audio = null;
        ObserveRundownStarts();
    }

    /// <summary>Titre qui suivra vraiment celui en cours, heures fixes comprises, et l'instant où il le coupera.</summary>
    private (RundownRow? Row, DateTimeOffset? CutAt) ForecastNext()
    {
        if (rundownMode != RundownMode.Manual && fixedArmed && rundownSchedule is { } schedule &&
            schedule.Upcoming.Count == rundownRows.Count - rundownNext)
        {
            for (int i = 0; i < schedule.Upcoming.Count; i++)
            {
                int index = rundownNext + i;
                if (schedule.Upcoming[i].Skipped || !rundownRows[index].IsTrack)
                    continue;
                foreach (var point in fixedPoints)
                {
                    if (point.Index == index && point.Mode == FixedTimeMode.Hard)
                        return (rundownRows[index], point.At);
                }
                return (rundownRows[index], null);
            }
        }
        return (NextRundownRow, null);
    }

    private string FixedNotice()
    {
        if (fixedForecast is { } forecast && forecast.Point.Index < rundownRows.Count &&
            rundownRows[forecast.Point.Index] is { Failed: true, Fixed: { } wanted } failed)
            return string.Format(RundownText.FixedFailed, failed.Display.Title, RundownRow.FormatFixed(wanted.Time));
        if (AdBreakWarning() is { Length: > 0 } warning)
            return warning;
        return RundownFixedTimes.OutOfOrder(fixedPoints) ? RundownText.FixedOutOfOrder : "";
    }

    private void ShowFixedTime()
    {
        var now = rundownClock.Now;
        if (fixedForecast is not { } forecast || forecast.Point.Index >= rundownRows.Count ||
            rundownRows[forecast.Point.Index] is not { Fixed: { } wanted } row || forecast.Point.At - now > FixedHorizon)
        {
            bannerModel.FixedTime.Clear();
            return;
        }
        bannerModel.FixedTime.Show(row.Display.Title, wanted, forecast.Point.At - now,
            fixedArmed ? forecast.Drift : null, row.Failed);
    }
}

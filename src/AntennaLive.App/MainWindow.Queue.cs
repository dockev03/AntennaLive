using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace AntennaLive.App;

public partial class MainWindow
{
    private readonly ObservableCollection<RundownRow> rundownRows = [];
    private readonly IClock rundownClock;
    private RundownAudio? rundownSource;
    private RundownLaunch? publishedLaunch;
    private RundownMode rundownMode;
    private int rundownNext;
    private bool rundownArmed;
    private bool rundownStartRequested;
    private CancellationTokenSource? rundownPreparation;
    private bool rundownSuspended;
    private bool rundownPreparingAfterEdit;
    private RundownSchedule? rundownSchedule;

    /// <summary>Prochain titre à son rang, sans tenir compte des heures fixes.</summary>
    private RundownReference? rundownReference;

    private int NextInOrder => NextEligibleTrack(rundownNext);

    private int NextEligibleTrack(int index)
    {
        index = RundownSequence.NextTrack(rundownRows, index);
        while (index < rundownRows.Count && SkipsTrack(index))
            index = RundownSequence.NextTrack(rundownRows, index + 1);
        return index;
    }

    private bool IsOutsideValidity(RundownRow row) => !players.CanStartMedia(row.Display.MediaId);

    /// <summary>Titre à passer sans l'attendre : hors validité en Auto, ou écran qui ne peut pas partir (POR-17).</summary>
    private bool SkipsTrack(int index) => AdBreakRefused(rundownRows, index) ||
        ChronicleWindowClosed(rundownRows[index]) ||
        (rundownMode == RundownMode.Auto && SkipOutsideValidity(index));

    /// <summary>Aucun départ d'une chronique après sa fenêtre, même à la main (POR-09) ; le moteur la refuse aussi.</summary>
    private bool ChronicleWindowClosed(RundownRow row) =>
        row.IsPlayable && row.Media.Portal is { IsChronicle: true, WindowEnd: { } end } && end <= rundownClock.Now;

    private bool SkipOutsideValidity(int index)
    {
        var row = rundownRows[index];
        if (!IsOutsideValidity(row))
            return false;
        var now = rundownClock.Now;
        foreach (var point in fixedPoints)
        {
            if (point.Index == index && point.Mode == FixedTimeMode.Hard && point.At > now && CanStartAtFixedTime(point, now))
                return false;
        }
        return true;
    }

    private bool CanStartAtFixedTime(FixedPoint point, DateTimeOffset now) =>
        players.CanStartMedia(rundownRows[point.Index].Display.MediaId, point.At > now ? point.At - now : default);

    /// <summary>
    /// Prochain titre : les lignes entre <c>rundownNext</c> et lui seront passées à son départ. Une fois son heure venue,
    /// l'élément calé prend la place du prochain titre (CON-14), sauf en Manuel.
    /// </summary>
    private int NextTrackIndex => rundownMode != RundownMode.Manual && fixedDue is { } due
        ? Math.Max(NextInOrder, rundownRows.IndexOf(due)) : NextInOrder;

    private RundownRow? NextRundownRow => NextTrackIndex is var index && index < rundownRows.Count ? rundownRows[index] : null;

    /// <summary>Vrai si une ligne Stop ou Micro attend l'animateur avant le prochain titre (CON-13).</summary>
    private bool RundownHeld => RundownSequence.Holds(rundownRows, rundownNext, NextInOrder, rundownMode);

    private bool RundownOwnsDecks => ((rundownArmed || AdBreakContinues) && NextRundownRow != null) || rundownStartRequested ||
        (rundownSource is { } source && SnapshotFor(source).State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused);

    private PlayerSnapshot SnapshotFor(RundownAudio audio)
    {
        var snapshot = players[audio.Deck].Snapshot;
        return ReferenceEquals(snapshot.Display, audio.TrackDisplay) ? snapshot : default;
    }

    private void AddToRundown(IReadOnlyList<MediaRow> tracks)
    {
        RecordRundownUndo();
        foreach (var track in tracks)
            rundownRows.Add(new RundownRow(track));
        RefreshRundownEstimates();
        if (timer.IsEnabled)
            RefreshRundownQueue();
    }

    private void RundownModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RundownModePicker.SelectedIndex < 0)
            return;
        rundownMode = (RundownMode)RundownModePicker.SelectedIndex;
        ShowRundownMode();
        rundownPreparingAfterEdit = false;
        var snapshot = rundownSource is { } source ? SnapshotFor(source) : default;
        rundownStartRequested = false;
        rundownArmed = !rundownSuspended && timer.IsEnabled &&
            (RundownTiming.CanStartFromIdle(rundownMode) ||
                (rundownMode == RundownMode.Assisted && IsPlaying(snapshot)));
        if (rundownArmed && rundownMode == RundownMode.Auto)
            ArmFixedTimes();
        UpdateFixedPoints();
        if (rundownArmed && rundownMode == RundownMode.Auto &&
            snapshot.State is PlayerState.Empty or PlayerState.Loaded or PlayerState.Played &&
            NextRundownRow is { } next && !WaitsForHour(NextTrackIndex))
        {
            next.Retry();
            rundownStartRequested = true;
        }
        if (timer.IsEnabled)
            RefreshRundownQueue();
        RefreshRundownEstimates();
    }

    /// <summary>Le bandeau commun suit le mode du conducteur choisi dans la fenêtre principale.</summary>
    private void ShowRundownMode() => bannerModel.SetRundownMode(RundownModePicker.SelectedIndex switch
    {
        1 => Strings.RundownAssisted,
        2 => Strings.RundownAuto,
        _ => Strings.RundownManual
    });

    private void StartRundownClick(object sender, RoutedEventArgs e) => StartRundown();

    private void StartRundown()
    {
        if (output.Mode == OutputMode.Offline)
            return;
        if (rundownSource is { } source && SnapshotFor(source).State == PlayerState.Paused)
        {
            PlayCurrent((int)source.Deck);
            return;
        }
        if (AdBreakTooEarly(NextTrackIndex))
            RefreshAdBreaks(); // Les titres qui suivent passent devant.
        if (NextRundownRow is not { } next)
            return;
        if (AdBreakTooEarly(NextTrackIndex))
        {
            Error.Text = PortalText.ScreenTooEarly;
            return;
        }
        if (IsOutsideValidity(next))
        {
            RundownStatus.Text = LibraryText.OutsideValidity;
            return;
        }
        next.Retry();
        rundownStartRequested = true;
        rundownArmed = rundownMode != RundownMode.Manual;
        RefreshRundownQueue();
    }

    private void RefreshRundownQueue()
    {
        if (rundownSuspended || output.Mode == OutputMode.Offline)
            return;
        ObserveRundownStarts();
        if (rundownSource is { Failed: true })
        {
            // Un son d'écran illisible en pleine lecture ne prive pas l'antenne des suivants (POR-04).
            bool resume = AdBreakContinues;
            rundownArmed = resume && rundownMode != RundownMode.Manual;
            rundownStartRequested = resume;
            rundownSource = null;
        }
        while (NextRundownRow is { IsAdBreak: true, Audio.Failed: true } unreadable)
            unreadable.MarkFailed();

        RefreshFixedTimes();
        int nextIndex = NextTrackIndex;
        bool waits = WaitsForHour(nextIndex);
        bool tooEarly = AdBreakTooEarly(nextIndex);
        bool continues = AdBreakContinues;
        var next = NextRundownRow;
        if (next is { Audio.Failed: true })
            next.MarkFailed();
        if ((next is null && rundownSource != null) || next?.Failed == true)
            rundownArmed = rundownStartRequested = false;

        var current = rundownSource;
        var snapshot = current is null ? default : SnapshotFor(current);
        bool currentOnDeck = current != null && snapshot.Display != null;
        bool queued = next?.Audio is { } pending &&
            (publishedLaunch?.Next == pending || publishedLaunch?.Following?.Next == pending);
        if (rundownArmed && rundownMode == RundownMode.Auto && next is not null &&
            publishedLaunch is { } previous && !players.CanStartMedia(previous.Next.TrackDisplay?.MediaId))
            rundownPreparingAfterEdit = true;
        if (currentOnDeck && snapshot.State == PlayerState.Played && !queued && !rundownStartRequested &&
            !rundownPreparingAfterEdit && !continues && (!waits || RundownHeld))
            rundownArmed = false;
        if (currentOnDeck && next?.Audio?.Deck == current!.Deck)
            MoveFixedToFreeDeck(next, snapshot);

        var transition = currentOnDeck ? rundownRows[rundownNext - 1].Transition : RundownTransition.Auto;
        int followingIndex = NextEligibleTrack(nextIndex + 1);
        RundownLaunch? launch = null;
        if (next is { Audio: { } audio, Failed: false } && loadingIndex is not (0 or 1))
        {
            bool autoInitial = rundownArmed && !waits && current is null && RundownTiming.CanStartFromIdle(rundownMode);
            if (!IsOutsideValidity(next) && !tooEarly && (rundownStartRequested || autoInitial || (continues && currentOnDeck) ||
                (rundownArmed && !waits && currentOnDeck && RundownTiming.CanAdvance(rundownMode, transition) && !RundownHeld)))
            {
                var following = followingIndex < rundownRows.Count &&
                    ((rundownArmed && RundownTiming.CanAdvance(rundownMode, next.Transition)) ||
                        AdBreaks.SameBlock(next, rundownRows[followingIndex])) && !WaitsForHour(followingIndex) &&
                    !RundownSequence.Holds(rundownRows, nextIndex + 1, followingIndex, rundownMode) &&
                    rundownRows[followingIndex].Audio is { Failed: false } prepared
                    ? new RundownLaunch(audio, prepared, next.Transition, false) : null;
                launch = new RundownLaunch(currentOnDeck ? current : null, audio, transition, rundownStartRequested || autoInitial)
                {
                    Following = following
                };
            }
        }
        PublishRundown(launch);
        if (launch is not null || !rundownArmed || RundownHeld)
            rundownPreparingAfterEdit = false;

        PublishStudioState();
        StartRundownButton.IsEnabled = snapshot.State == PlayerState.Paused || next is not null;
        StartRundownButton.Content = snapshot.State == PlayerState.Paused ? Strings.Play : Strings.RundownStart;
        RundownStatus.Text = next is not null && IsOutsideValidity(next) ? LibraryText.OutsideValidity :
            next?.IsMissing == true ? RundownText.MissingNext :
            next?.Failed == true ? Strings.RundownPrepareFailed :
            next != null && next.Audio is null ? Strings.RundownPreparing : FixedNotice();

        if (rundownPreparation is null && next is not null)
        {
            var firstDeck = current?.Deck == PlayerId.DeckA ? PlayerId.DeckB : PlayerId.DeckA;
            if (next.Audio is null && !next.Failed && !(next.IsPlayable && next.Media.Path.Length == 0))
                _ = PrepareRundownAsync(next, firstDeck, lifetime.Token);
            else if (next.Audio is not null && followingIndex < rundownRows.Count &&
                rundownRows[followingIndex] is { Audio: null, Failed: false } following &&
                !(following.IsPlayable && following.Media.Path.Length == 0))
                _ = PrepareRundownAsync(following,
                    firstDeck == PlayerId.DeckB ? PlayerId.DeckA : PlayerId.DeckB,
                    lifetime.Token);
        }
    }

    private void ObserveRundownStarts()
    {
        int before = rundownNext;
        // Un titre à son rang et un élément calé ont pu partir dans le même intervalle : les prendre dans l'ordre.
        while (StartedIndex() is var index && index < rundownRows.Count)
        {
            var row = rundownRows[index];
            var audio = row.Audio!;
            int inOrder = NextInOrder;
            rundownSource = audio;
            var startedAt = rundownClock.Now;
            if (rundownReference is null)
            {
                var points = RundownFixedTimes.Points(rundownRows, index + 1, openRundown?.AirDate,
                    startedAt, startedAt, time.LocalTimeZone);
                var plan = RundownSequence.Schedule(rundownRows, index + 1, new(row, TimeSpan.Zero, true),
                    startedAt, rundownMode, true, players.DefaultFades.Crossfade, points, fixedArmed: true,
                    skipTrack: SkipsTrack);
                rundownReference = new(rundownRows, index + 1, plan);
            }
            row.StartedAt = startedAt;
            if (audio.BeatMixOutcome is { } beatMix)
                Log.Information("Enchaînement calé (AUD-18) : {Outcome}", beatMix);
            AdBreakStarted(row);
            if (!row.IsAdBreak)
                webhooks?.TrackStarted(row.Display.Title, row.Display.Artist);
            if (rundownNext > 0)
            {
                var previous = rundownRows[rundownNext - 1];
                previous.IsPlayed = true;
                previous.Audio = null;
            }
            for (int i = rundownNext; i < index; i++)
            {
                if (i < inOrder && !rundownRows[i].IsTrack)
                    rundownRows[i].StartedAt = row.StartedAt;
                else
                {
                    rundownRows[i].Audio?.Cancel(); // Sautée par l'heure fixe.
                    rundownRows[i].Audio = null;
                }
                rundownRows[i].IsPlayed = true;
            }
            rundownNext = index + 1;
            rundownStartRequested = false;
            ArmFixedTimes();
            if (faderLaunch == audio)
                ArmAfterFader();
            else if (row.HasFixed && rundownMode != RundownMode.Manual)
                rundownArmed = true; // L'heure dure relance la suite, même après un Stop ou un Micro.
        }
        if (rundownNext > 0 && rundownSource is { } current &&
            SnapshotFor(current).State is PlayerState.Played or PlayerState.Loaded)
            rundownRows[rundownNext - 1].IsPlayed = true;

        if (before != rundownNext)
            RefreshRundownEstimates();

        int StartedIndex()
        {
            int i = rundownNext;
            while (i < rundownRows.Count && rundownRows[i].Audio?.Started != true)
                i++;
            return i;
        }
    }

    private void PublishRundown(RundownLaunch? launch)
    {
        if (publishedLaunch == launch)
            return;
        publishedLaunch = launch;
        players.SetRundownLaunch(launch);
    }

    private async Task PrepareRundownAsync(RundownRow row, PlayerId deck, CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        rundownPreparation = request;
        try
        {
            var audio = await players.PrepareRundownAsync(deck, row.Media, row.Display, request.Token, openRundown?.Id);
            if (request.IsCancellationRequested)
                audio.Cancel();
            else
                row.Audio = audio;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!request.IsCancellationRequested)
                row.MarkFailed();
        }
        finally
        {
            if (rundownPreparation == request)
                rundownPreparation = null;
        }
    }

    private void SuspendRundown()
    {
        rundownSuspended = true;
        rundownPreparingAfterEdit = false;
        rundownArmed = rundownStartRequested = adBreakChained = false;
        PublishRundown(null);
        rundownPreparation?.Cancel();
        rundownPreparation = null;
        faderLaunch = null;
        faderStart.ClearPlans();
        DisarmFixedTimes();
    }

    private void ResetRundownPreparation()
    {
        ObserveRundownStarts();
        for (int i = rundownNext; i < rundownRows.Count; i++)
        {
            rundownRows[i].Audio?.Cancel();
            rundownRows[i].Audio = null;
        }
        rundownSuspended = false;
    }

    private void StopSource(int index)
    {
        if (rundownSource?.Deck == (PlayerId)index || publishedLaunch?.Next.Deck == (PlayerId)index)
            DisarmRundown();
        if ((PlayerId)index == PlayerId.DeckA)
            panic.Dismiss(); // L'animateur arrête le secours lui-même : ne pas relancer le titre suivant.
        Report(players[(PlayerId)index].TryStop());
    }

    private void DisarmRundown()
    {
        rundownPreparingAfterEdit = false;
        rundownArmed = rundownStartRequested = adBreakChained = false;
        PublishRundown(null);
    }

    /// <summary>Ce que la prévision du conducteur demande, à cet instant ; sert aussi à l'ajustement (CON-23).</summary>
    private RundownForecastInput CurrentForecastInput(out PlayerSnapshot snapshot)
    {
        var now = rundownClock.Now;
        snapshot = rundownSource is { } active ? SnapshotFor(active) : default;
        bool hasPlayingTime = IsPlaying(snapshot) || snapshot.State == PlayerState.Paused;
        RundownPlayback? playback = rundownSource is null ? null
            : new(rundownRows[rundownNext - 1], hasPlayingTime ? snapshot.Position : null, IsPlaying(snapshot))
            {
                Speed = snapshot.Speed,
                // Départ calé sur le temps (AUD-18) prévu par le moteur pour le titre suivant.
                BeatMixStart = NextRundownRow?.Audio?.BeatMixStart
            };
        UpdateFixedPoints();
        return new(rundownRows, rundownNext, playback, now, rundownMode, rundownArmed, players.DefaultFades.Crossfade,
            fixedPoints, fixedArmed, SkipsTrack);
    }

    private void RefreshRundownEstimates()
    {
        var input = CurrentForecastInput(out var snapshot);
        var now = input.Now;
        var playback = input.Current;
        bool hasPlayingTime = IsPlaying(snapshot) || snapshot.State == PlayerState.Paused;
        var schedule = input.Schedule();
        rundownSchedule = schedule;
        fixedForecast = schedule.Fixed;
        for (int i = 0; i < rundownRows.Count; i++)
        {
            var row = rundownRows[i];
            row.Estimate = i >= rundownNext ? Describe(schedule.Upcoming[i - rundownNext])
                : row.StartedAt?.ToString("HH:mm:ss") ?? "";
        }

        ShowRundownStates(lastOnAir);
        bool hasUpcoming = rundownNext < rundownRows.Count;
        var end = hasUpcoming ? schedule.End
            : new RundownEstimate(now + (hasPlayingTime ? snapshot.Remaining : TimeSpan.Zero), snapshot.State == PlayerState.Paused);
        RundownRemaining.Text = string.Format(Strings.RundownRemaining,
            FormatTime(TimeSpan.FromSeconds(Math.Ceiling((end.At - now).TotalSeconds)), tenths: false));
        RundownFinish.Text = string.Format(Strings.RundownFinish, hasUpcoming || hasPlayingTime ? Describe(end) : Strings.Empty);

        if (rundownReference is null)
            bannerModel.SetRundownDrift(null);
        else if (hasUpcoming || hasPlayingTime)
            bannerModel.SetRundownDrift(rundownReference.Compare(rundownRows, rundownNext, schedule with { End = end }));

        ShowFixedTime();
        PublishRegieTiming(playback, schedule, end, now);

        static string Describe(RundownEstimate estimate)
        {
            if (estimate.Skipped)
                return RundownText.WillSkip;
            string time = estimate.At.ToString("HH:mm:ss");
            return estimate.Provisional ? string.Format(Strings.RundownApproximate, time) : time;
        }
    }
}

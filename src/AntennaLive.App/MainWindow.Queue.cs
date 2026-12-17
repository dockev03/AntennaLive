using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using AntennaLive.Core;
using CommunityToolkit.Mvvm.ComponentModel;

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

    private RundownRow? NextRundownRow => rundownNext < rundownRows.Count ? rundownRows[rundownNext] : null;

    private bool RundownOwnsDecks => (rundownArmed && NextRundownRow != null) || rundownStartRequested ||
        (rundownSource is { } source && SnapshotFor(source).State is PlayerState.Playing or PlayerState.Ending or PlayerState.Paused);

    private PlayerSnapshot SnapshotFor(RundownAudio audio)
    {
        var snapshot = players[audio.Deck].Snapshot;
        return ReferenceEquals(snapshot.Display, audio.TrackDisplay) ? snapshot : default;
    }

    private void AddToRundown(IReadOnlyList<MediaRow> tracks)
    {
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
        if (rundownArmed && rundownMode == RundownMode.Auto &&
            snapshot.State is PlayerState.Empty or PlayerState.Loaded or PlayerState.Played &&
            NextRundownRow is { } next)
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
            if (source.Deck == PlayerId.DeckA || output.Mode == OutputMode.XUsb)
            {
                rundownArmed = rundownMode != RundownMode.Manual;
                Report(players[source.Deck].TryPlay());
                return;
            }
        }
        if (NextRundownRow is not { } next)
            return;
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
        if (rundownSource is { } source &&
            (source.Failed || (source.Deck == PlayerId.DeckB && output.Mode == OutputMode.Wasapi)))
        {
            rundownArmed = rundownStartRequested = false;
            rundownSource = null;
        }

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
        if (currentOnDeck && snapshot.State == PlayerState.Played && !queued && !rundownStartRequested &&
            !rundownPreparingAfterEdit)
            rundownArmed = false;

        var transition = currentOnDeck ? rundownRows[rundownNext - 1].Transition : RundownTransition.Auto;
        RundownLaunch? launch = null;
        if (next is { Audio: { } audio, Failed: false } && loadingIndex is not (0 or 1))
        {
            bool autoInitial = rundownArmed && current is null && RundownTiming.CanStartFromIdle(rundownMode);
            if (rundownStartRequested || autoInitial ||
                (rundownArmed && currentOnDeck && RundownTiming.CanAdvance(rundownMode, transition)))
            {
                var following = rundownArmed && RundownTiming.CanAdvance(rundownMode, next.Transition) &&
                    rundownNext + 1 < rundownRows.Count && rundownRows[rundownNext + 1].Audio is { Failed: false } prepared
                    ? new RundownLaunch(audio, prepared, next.Transition, false) : null;
                launch = new RundownLaunch(currentOnDeck ? current : null, audio, transition, rundownStartRequested || autoInitial)
                {
                    Following = following
                };
            }
        }
        PublishRundown(launch);
        if (launch is not null || !rundownArmed)
            rundownPreparingAfterEdit = false;

        PublishStudioState();
        StartRundownButton.IsEnabled = snapshot.State == PlayerState.Paused || next is not null;
        StartRundownButton.Content = snapshot.State == PlayerState.Paused ? Strings.Play : Strings.RundownStart;
        RundownStatus.Text = next?.Failed == true ? Strings.RundownPrepareFailed :
            next != null && next.Audio is null ? Strings.RundownPreparing : "";

        if (rundownPreparation is null && next is not null)
        {
            var firstDeck = output.Mode == OutputMode.Wasapi ? PlayerId.DeckA :
                current?.Deck == PlayerId.DeckA ? PlayerId.DeckB : PlayerId.DeckA;
            if (next.Audio is null && !next.Failed)
                _ = PrepareRundownAsync(next, firstDeck, lifetime.Token);
            else if (next.Audio is not null && rundownNext + 1 < rundownRows.Count &&
                rundownRows[rundownNext + 1] is { Audio: null, Failed: false } following)
                _ = PrepareRundownAsync(following,
                    output.Mode == OutputMode.Wasapi || firstDeck == PlayerId.DeckB ? PlayerId.DeckA : PlayerId.DeckB,
                    lifetime.Token);
        }
    }

    private void ObserveRundownStarts()
    {
        int before = rundownNext;
        while (rundownNext < rundownRows.Count && rundownRows[rundownNext] is { Audio: { Started: true } audio } row)
        {
            rundownSource = audio;
            row.StartedAt = rundownClock.Now;
            webhooks?.TrackStarted(row.Display.Title, row.Display.Artist);
            if (rundownNext > 0)
            {
                var previous = rundownRows[rundownNext - 1];
                previous.IsPlayed = true;
                previous.Audio = null;
            }
            rundownNext++;
            rundownStartRequested = false;
            if (faderLaunch == audio)
                ArmAfterFader();
        }
        if (rundownNext > 0 && rundownSource is { } current &&
            SnapshotFor(current).State is PlayerState.Played or PlayerState.Loaded)
            rundownRows[rundownNext - 1].IsPlayed = true;

        if (before != rundownNext)
            RefreshRundownEstimates();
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
            var audio = await players.PrepareRundownAsync(deck, row.Media, row.Display, request.Token);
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
        rundownArmed = rundownStartRequested = false;
        PublishRundown(null);
        rundownPreparation?.Cancel();
        rundownPreparation = null;
        faderLaunch = null;
        faderStart.ClearPlans();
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
        rundownArmed = rundownStartRequested = false;
        PublishRundown(null);
    }

    private void RefreshRundownEstimates()
    {
        var now = rundownClock.Now;
        var estimate = now;
        var snapshot = rundownSource is { } active ? SnapshotFor(active) : default;
        bool hasPlayingTime = IsPlaying(snapshot) || snapshot.State == PlayerState.Paused;
        bool provisional = rundownSource is null && !rundownArmed;
        if (rundownSource is not null && rundownNext < rundownRows.Count)
        {
            var current = rundownRows[rundownNext - 1];
            var next = rundownRows[rundownNext];
            var offset = RundownTiming.NextOffset(current.Transition, current.Duration, current.Segue,
                next.Audio?.Crossfade ?? players.DefaultFades.Crossfade, next.Duration);
            if (hasPlayingTime)
                estimate = RundownTiming.EstimateNext(estimate, offset, snapshot.Position);
            provisional = !rundownArmed || !IsPlaying(snapshot) || !RundownTiming.CanAdvance(rundownMode, current.Transition);
        }
        for (int i = 0; i < rundownRows.Count; i++)
        {
            var row = rundownRows[i];
            string time = (row.StartedAt ?? estimate).ToString("HH:mm:ss");
            row.Estimate = provisional && row.StartedAt is null ? string.Format(Strings.RundownApproximate, time) : time;
            if (row.StartedAt is not null)
                continue;
            if (i + 1 == rundownRows.Count)
                continue;
            var next = rundownRows[i + 1];
            estimate += RundownTiming.NextOffset(row.Transition, row.Duration, row.Segue,
                next.Audio?.Crossfade ?? players.DefaultFades.Crossfade, next.Duration);
            provisional |= !RundownTiming.CanAdvance(rundownMode, row.Transition);
        }

        ShowRundownStates(lastOnAir);
        bool hasUpcoming = NextRundownRow is not null;
        var end = hasUpcoming
            ? estimate + rundownRows[^1].Duration
            : now + (hasPlayingTime ? snapshot.Remaining : TimeSpan.Zero);
        RundownRemaining.Text = string.Format(Strings.RundownRemaining,
            FormatTime(TimeSpan.FromSeconds(Math.Ceiling((end - now).TotalSeconds)), tenths: false));
        string finish = end.ToString("HH:mm:ss");
        if (hasUpcoming ? provisional : snapshot.State == PlayerState.Paused)
            finish = string.Format(Strings.RundownApproximate, finish);
        RundownFinish.Text = string.Format(Strings.RundownFinish, hasUpcoming || hasPlayingTime ? finish : Strings.Empty);
    }
}

/// <summary>État d'une ligne du conducteur, qui décide de sa couleur (UI.md, 07c).</summary>
public enum RundownRowState { Queued, Next, OnAir, Played }

public sealed class RundownRow(MediaRow track) : ObservableObject
{
    private string estimate = "";
    private bool isPlayed;
    private RundownRowState state;
    private double progress;
    public MediaItem Media => track.Track;
    public PlaybackDisplay Display { get; } = new(track.Track.Title, track.Track.Artist, track.Category.Value?.Color);
    /// <summary>Liseré de catégorie ; la couleur vient de la médiathèque, l'accent du thème sert de repli.</summary>
    public System.Windows.Media.Brush CategoryBrush { get; } = ThemeApplier.FromHex(track.Category.Value?.Color, ThemeApplier.Accent());
    public RundownRowState State { get => state; internal set => SetProperty(ref state, value); }
    /// <summary>Avancement de la lecture (0 à 1), significatif sur la ligne en cours seulement.</summary>
    public double Progress { get => progress; internal set => SetProperty(ref progress, value); }
    public string Title => string.IsNullOrWhiteSpace(Display.Artist) ? Display.Title :
        string.Format(Strings.RundownTitleArtist, Display.Title, Display.Artist);
    public string Estimate { get => estimate; set => SetProperty(ref estimate, value); }
    public bool IsPlayed { get => isPlayed; internal set => SetProperty(ref isPlayed, value); }
    public RundownTransition Transition { get; set; }
    internal RundownRow CopyForReplay() => new(track) { Transition = Transition };
    public RundownAudio? Audio { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    internal bool HasStarted => StartedAt is not null || Audio?.Started == true;
    public bool Failed { get; private set; }

    private (TimeSpan Start, TimeSpan End) Range => RundownTiming.PlaybackRange(Media.Duration, Media.Markers);
    public TimeSpan Duration => Audio?.Duration ?? Range.End - Range.Start;
    public TimeSpan? Segue => Audio is { } audio ? audio.Segue : RundownTiming.SegueOffset(Media.Markers, Range.Start, Range.End);
    public string DurationText => FormatDuration(Duration);
    internal TimeSpan? Intro => Media.Markers.IntroEnd is { } intro && intro > Range.Start && intro < Range.End
        ? intro - Range.Start : null;
    /// <summary>Durée entre le début de l'outro et la fin de lecture, si le repère existe.</summary>
    internal TimeSpan? Outro => Media.Markers.OutroStart is { } outro && outro > Range.Start && outro < Range.End
        ? Range.End - outro : null;
    public string IntroText => Intro is { } intro ? FormatDuration(intro) : "";

    private static string FormatDuration(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    public void MarkFailed()
    {
        Audio?.Cancel();
        Audio = null;
        Failed = true;
    }

    public void Retry() => Failed = false;

    public static IReadOnlyList<TransitionChoice> Choices { get; } =
    [
        new(RundownTransition.Auto, Strings.RundownAuto), new(RundownTransition.Stop, Strings.Stop),
        new(RundownTransition.Fade, Strings.RundownFade), new(RundownTransition.Cut, Strings.RundownCut)
    ];

    public sealed record TransitionChoice(RundownTransition Value, string Label);
}

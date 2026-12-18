using AntennaLive.Audio;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Bouton panique (ANI-03) : arrêt de tout, puis playlist de secours en boucle.</summary>
public sealed class PanicServiceTests
{
    private static readonly BackupTrack One = new("one.wav", "Un", "Alice", null);
    private static readonly BackupTrack Two = new("two.wav", "Deux", null, null);

    [Fact]
    public async Task SilencesEverythingThenStartsTheBackup()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();

        Assert.Equal(PanicPhase.Backup, panic.Phase);
        Assert.Equal(["disarm", "cancelpress"], outputs.Log.Take(2));
        Assert.Contains($"fade {PlayerId.DeckB}", outputs.Log);
        foreach (var lane in new[] { PlayerId.WallA, PlayerId.WallB, PlayerId.WallC, PlayerId.WallD })
            Assert.Contains($"fade {lane}", outputs.Log);
        for (var c = PlayerId.Cartridge1; c <= PlayerId.Cartridge8; c++)
            Assert.Contains($"pause {c}", outputs.Log);
        Assert.Equal("play one.wav", outputs.Log[^1]);
        Assert.DoesNotContain($"fade {PlayerId.DeckA}", outputs.Log); // Le lancement du secours fond déjà le lecteur A.
        Assert.Equal(TimeSpan.FromMilliseconds(300), outputs.LastFade);
        Assert.Contains("Alice - Un", panic.Status);
    }

    [Fact]
    public async Task AFailingStepDoesNotStopTheFollowingOnes()
    {
        var outputs = new FakeOutputs { FailDisarm = true, FailFade = PlayerId.WallB, FailPause = PlayerId.Cartridge2 };
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();

        Assert.Equal(PanicPhase.Backup, panic.Phase);
        Assert.Contains($"fade {PlayerId.WallD}", outputs.Log);
        Assert.Contains($"pause {PlayerId.Cartridge8}", outputs.Log);
        Assert.Equal("play one.wav", outputs.Log[^1]);
    }

    [Fact]
    public async Task EmptyBackupStillStopsEverythingAndSaysSo()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, []);
        await panic.TriggerAsync();

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Contains($"fade {PlayerId.DeckA}", outputs.Log);
        Assert.Equal(PanicText.NoBackup, panic.Status);
    }

    [Fact]
    public async Task NoBackupSourceBehavesLikeAnEmptyOne()
    {
        var outputs = new FakeOutputs();
        using var panic = new PanicService(outputs, null, () => TimeSpan.Zero, new ManualTime());
        await panic.TriggerAsync();
        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Contains($"fade {PlayerId.DeckA}", outputs.Log);
    }

    [Fact]
    public async Task UnreadableTrackIsSkipped()
    {
        var outputs = new FakeOutputs { Unreadable = "one.wav" };
        using var panic = Create(outputs, [One, Two]);
        await panic.TriggerAsync();

        Assert.Equal(PanicPhase.Backup, panic.Phase);
        Assert.Equal(Two, panic.Current);
    }

    [Fact]
    public async Task AllTracksUnreadableStopsTheDeckAndReports()
    {
        var outputs = new FakeOutputs { Unreadable = "*" };
        using var panic = Create(outputs, [One, Two]);
        await panic.TriggerAsync();

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Equal(PanicText.BackupFailed, panic.Status);
        Assert.Contains($"fade {PlayerId.DeckA}", outputs.Log);
    }

    [Fact]
    public async Task SourceFailureStillSilences()
    {
        var outputs = new FakeOutputs();
        using var panic = new PanicService(outputs, new FakeSource(throws: true), () => TimeSpan.Zero, new ManualTime());
        await panic.TriggerAsync();

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Contains($"pause {PlayerId.Cartridge1}", outputs.Log);
    }

    [Fact]
    public async Task SecondTriggerWhileBackupPlaysDoesNothing()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();
        int count = outputs.Log.Count;
        await panic.TriggerAsync();
        Assert.Equal(count, outputs.Log.Count);
    }

    [Fact]
    public async Task NextTrackStartsWhenTheCurrentOneEndsAndTheListLoops()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One, Two]);
        await panic.TriggerAsync();
        var first = panic.Current!;

        outputs.State = BackupDeckState.Finished;
        panic.Tick();
        await Until(() => panic.Current != first);
        var second = panic.Current!;
        Assert.NotEqual(first, second);

        outputs.State = BackupDeckState.Finished;
        panic.Tick();
        await Until(() => panic.Current == first);
        Assert.Equal(PanicPhase.Backup, panic.Phase);
    }

    [Fact]
    public async Task TakeOverEndsTheBackupOnlyAfterTheGracePeriod()
    {
        var outputs = new FakeOutputs();
        var time = new ManualTime();
        using var panic = new PanicService(outputs, new FakeSource([One]), () => TimeSpan.Zero, time);
        await panic.TriggerAsync();

        outputs.State = BackupDeckState.TakenOver;
        panic.Tick();
        time.Advance(0.5);
        panic.Tick();
        Assert.Equal(PanicPhase.Backup, panic.Phase); // Le lecteur n'affiche pas encore le titre de secours.

        outputs.State = BackupDeckState.Playing;
        panic.Tick();
        time.Advance(2);
        panic.Tick();
        Assert.Equal(PanicPhase.Backup, panic.Phase);

        outputs.State = BackupDeckState.TakenOver;
        panic.Tick();
        time.Advance(PanicService.TakeOverGrace.TotalSeconds);
        panic.Tick();
        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.DoesNotContain(outputs.Log, entry => entry.StartsWith($"fade {PlayerId.DeckA}"));
    }

    [Fact]
    public async Task StopBackupFadesTheDeckAndEndsTheLoop()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();
        panic.StopBackup();

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Equal($"fade {PlayerId.DeckA}", outputs.Log[^1]);
        outputs.State = BackupDeckState.Finished;
        int count = outputs.Log.Count;
        panic.Tick();
        Assert.Equal(count, outputs.Log.Count); // Plus rien ne se relance.
    }

    [Fact]
    public async Task DismissEndsTheBackupWithoutTouchingTheAudio()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();
        int count = outputs.Log.Count;
        panic.Dismiss();

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Equal(count, outputs.Log.Count);
    }

    [Fact]
    public async Task BackupCanBeTriggeredAgainAfterItEnded()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();
        panic.StopBackup();
        await panic.TriggerAsync();
        Assert.Equal(PanicPhase.Backup, panic.Phase);
    }

    [Fact]
    public async Task AutomaticBackupUsesDeckAWithoutSilencingOtherPlayers()
    {
        var outputs = new FakeOutputs();
        using var panic = Create(outputs, [One]);
        await panic.TriggerForSilenceAsync(() => true, default);
        await panic.TriggerForSilenceAsync(() => true, default);

        Assert.Equal(PanicPhase.Backup, panic.Phase);
        Assert.Equal(["play one.wav", "disarm"], outputs.Log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AutomaticBackupFailureLeavesAllPlayersAlone(bool unreadable)
    {
        var outputs = new FakeOutputs { Unreadable = "*" };
        using var panic = Create(outputs, unreadable ? [One] : []);
        await panic.TriggerForSilenceAsync(() => true, default);

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Equal(unreadable ? PanicText.BackupFailed : PanicText.NoBackup, panic.Status);
        Assert.Empty(outputs.Log);
    }

    [Fact]
    public async Task RecoveredProgrammeCancelsAutomaticBackupDuringPreparation()
    {
        bool silent = true;
        var outputs = new FakeOutputs { OnPrepare = _ => { silent = false; return Task.CompletedTask; } };
        using var panic = Create(outputs, [One]);
        await panic.TriggerForSilenceAsync(() => silent, default);

        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Empty(outputs.Log);
    }

    [Fact]
    public async Task ManualPanicCanInterruptAnAutomaticStart()
    {
        int preparing = 0;
        var outputs = new FakeOutputs
        {
            OnPrepare = token => ++preparing == 1 ? Task.Delay(Timeout.InfiniteTimeSpan, token) : Task.CompletedTask
        };
        using var panic = Create(outputs, [One]);
        var automatic = panic.TriggerForSilenceAsync(() => true, default);
        Assert.Equal(PanicPhase.Silencing, panic.Phase);
        await panic.TriggerAsync();
        await automatic;

        Assert.Equal(PanicPhase.Backup, panic.Phase);
        Assert.Contains("cancelpress", outputs.Log);
        Assert.Single(outputs.Log, entry => entry == "play one.wav");
    }

    [Fact]
    public async Task StopCancelsANextBackupTrackStillBeingPrepared()
    {
        int preparing = 0;
        var outputs = new FakeOutputs
        {
            OnPrepare = token => ++preparing == 1 ? Task.CompletedTask : Task.Delay(Timeout.InfiniteTimeSpan, token)
        };
        using var panic = Create(outputs, [One]);
        await panic.TriggerAsync();
        outputs.State = BackupDeckState.Finished;
        panic.Tick();
        panic.StopBackup();

        Assert.Equal(2, preparing);
        Assert.Equal(PanicPhase.Idle, panic.Phase);
        Assert.Single(outputs.Log, entry => entry == "play one.wav");
    }

    private static PanicService Create(FakeOutputs outputs, IReadOnlyList<BackupTrack> tracks) =>
        new(outputs, new FakeSource(tracks), () => TimeSpan.FromMilliseconds(300), new ManualTime(), new Random(1));

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition(), "Condition non atteinte.");
    }

    private sealed class FakeSource : IBackupSource
    {
        private readonly IReadOnlyList<BackupTrack> tracks;
        private readonly bool throws;

        public FakeSource(IReadOnlyList<BackupTrack> tracks) => this.tracks = tracks;
        public FakeSource(bool throws) { tracks = []; this.throws = throws; }

        public Task<IReadOnlyList<BackupTrack>> LoadAsync(CancellationToken token) =>
            throws ? throw new InvalidOperationException("base illisible") : Task.FromResult(tracks);
    }

    private sealed class FakeOutputs : IPanicOutputs
    {
        public List<string> Log { get; } = [];
        public bool FailDisarm { get; init; }
        public PlayerId? FailFade { get; init; }
        public PlayerId? FailPause { get; init; }
        public string? Unreadable { get; init; }
        public Func<CancellationToken, Task>? OnPrepare { get; init; }
        public BackupDeckState State { get; set; } = BackupDeckState.Playing;
        public TimeSpan LastFade { get; private set; }

        public void DisarmRundown()
        {
            Log.Add("disarm");
            if (FailDisarm)
                throw new InvalidOperationException();
        }

        public void CancelCartWallPress() => Log.Add("cancelpress");

        public bool FadeStop(PlayerId id, TimeSpan fade)
        {
            Log.Add($"fade {id}");
            LastFade = fade;
            return FailFade == id ? throw new InvalidOperationException() : true;
        }

        public bool Pause(PlayerId id)
        {
            Log.Add($"pause {id}");
            return FailPause == id ? throw new InvalidOperationException() : true;
        }

        public async Task PlayBackupAsync(BackupTrack track, TimeSpan fadeOut, CancellationToken token, Func<bool>? canPlay = null)
        {
            if (OnPrepare is { } prepare)
                await prepare(token);
            if (canPlay?.Invoke() == false)
                throw new OperationCanceledException();
            if (Unreadable == "*" || Unreadable == track.Path)
                throw new IOException();
            Log.Add($"play {track.Path}");
            LastFade = fadeOut;
            State = BackupDeckState.Playing;
        }

        public BackupDeckState DeckState(BackupTrack track) => State;
    }
}

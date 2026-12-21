using AntennaLive.Core;
using AntennaLive.Audio;

namespace AntennaLive.App;

public partial class MainWindow
{
    private PanicService panic = null!;
    private StudioBannerModel bannerModel = null!;
    private CartWallPreferences panicFade = null!;
    /// <summary>Cart wall affiché, nul quand sa fenêtre est fermée.</summary>
    private CartWallViewModel? cartWallModel;

    private void InitializePanic(IBackupSource? backup, TimeProvider time, StationIdentity? station, X32StatusViewModel x32Status)
    {
        panicFade = new CartWallPreferences(rundownSettings);
        panic = new PanicService(new PanicOutputs(this), backup, () => panicFade.StopFade, time);
        panic.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(PanicService.Phase) && panic.Phase == PanicPhase.Backup)
                backupWasPlaying = true;
        };
        bannerModel = new StudioBannerModel(
            new StudioClock(rundownClock is RehearsalClock shifted ? new ShiftedTimeProvider(time, shifted) : time), micOnAir, panic, new PanicHold(time), station, x32Status);
        Banner.DataContext = bannerModel;
    }

    /// <summary>Le fondu de la panique est celui de l'arrêt du cart wall (CW-05, 300 ms par défaut).</summary>
    private Task LoadPanicFadeAsync(CancellationToken token) => panicFade.LoadAsync(token);

    private sealed class PanicOutputs(MainWindow window) : IPanicOutputs
    {
        private PlaybackDisplay? backupDisplay;

        public void DisarmRundown()
        {
            window.output.StopOutputTest();
            window.SuspendRundown();
            window.ResetRundownPreparation();
            window.rundownSource = null;
        }

        public void CancelCartWallPress() => window.cartWallCore?.CancelPending();

        public bool FadeStop(PlayerId id, TimeSpan fade) => window.players[id].TryFadeStop(fade);

        public bool Pause(PlayerId id) => window.players[id].TryPause();

        public async Task PlayBackupAsync(BackupTrack track, TimeSpan fadeOut, CancellationToken token, Func<bool>? canPlay = null)
        {
            var display = new PlaybackDisplay(track.Title, track.Artist, track.CategoryColor)
            {
                MediaId = track.MediaId,
                IsBackup = true
            };
            await window.players[PlayerId.DeckA].PlayReplacingAsync(track.Path, fadeOut, display, false, token, canPlay: canPlay);
            backupDisplay = display;
        }

        public BackupDeckState DeckState(BackupTrack track)
        {
            var snapshot = window.players[PlayerId.DeckA].Snapshot;
            if (!ReferenceEquals(snapshot.Display, backupDisplay))
                return BackupDeckState.TakenOver;
            return snapshot.State == PlayerState.Played ? BackupDeckState.Finished : BackupDeckState.Playing;
        }
    }
}

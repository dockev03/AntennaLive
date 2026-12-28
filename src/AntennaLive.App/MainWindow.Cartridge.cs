using System.Windows;
using System.Windows.Threading;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class MainWindow
{
    private CartridgeWindow? cartridgeWindow;
    private CartridgeViewModel? cartridgeModel;
    private RegieColumnModel? regieModel;
    private OnAirDeskRegieSync? regieSync;
    private Task? cartridgeStart;
    private RecorderViewModel? recorder;
    private Func<AirReplayViewModel>? createAirReplay;
    private AirReplayWindow? airReplayWindow;
    private AirBufferViewModel? airBuffer;
    private readonly DispatcherTimer cartridgeTimer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    internal void InitializeOnAirDeskRegie(OnAirDeskRegieSync sync) => regieSync = sync;

    internal void InitializeRecorder(RecorderViewModel model)
    {
        recorder = model;
        model.LibraryChanged += () => library?.RefreshCatalog();
    }

    internal void InitializeAirBuffer(AirBufferViewModel model) => airBuffer = model;

    internal void InitializeAirReplay(Func<AirReplayViewModel> create) => createAirReplay = create;

    /// <summary>Réécoute antenne (ANI-13) : une seule fenêtre, pré-écoute sur la voie Preview, envoi sans lancer.</summary>
    private void ShowAirReplay()
    {
        if (createAirReplay is null)
            return;
        if (airReplayWindow is null)
        {
            var model = createAirReplay();
            model.Play = path => preview.PlayFileAsync(model, path, lifetime.Token);
            model.Stop = () => preview.StopAsync(model);
            model.PlayedPosition = () => preview.IsPlayingFor(model) && output.PreviewSnapshot is
            { State: PlayerState.Playing or PlayerState.Ending or PlayerState.Paused } snapshot ? snapshot.Position : null;
            model.LoadIntoCartridge = async mediaId =>
            {
                var cartridges = EnsureCartridges();
                await cartridgeStart!;
                return await cartridges.LoadFirstFreeAsync(mediaId);
            };
            model.LibraryChanged += () => library?.RefreshCatalog();
            airReplayWindow = new AirReplayWindow(model) { Owner = cartridgeWindow ?? (Window)this };
            shortcuts.Attach(airReplayWindow);
            airReplayWindow.Closed += (_, _) => airReplayWindow = null;
            airReplayWindow.Show();
        }
        if (airReplayWindow.WindowState == WindowState.Minimized)
            airReplayWindow.WindowState = WindowState.Normal;
        airReplayWindow.Activate();
    }

    private void CartridgeClick(object sender, RoutedEventArgs e) => ShowCartridges();

    /// <summary>
    /// Le cartoucheur vit avec l'application, pas avec sa fenêtre : ses cartouches sont chargées dès que la sortie audio
    /// est active et rembobinées en fin de fichier, fenêtre ouverte ou non. Le fader start les trouve donc prêtes.
    /// </summary>
    private CartridgeViewModel EnsureCartridges()
    {
        if (cartridgeModel is null)
        {
            var model = cartridgeModel = new CartridgeViewModel(cartridgeSlots, players, () => output.Mode != OutputMode.Offline,
                new CartridgePreferences(rundownSettings), faderStart.Describe, () => output.Mode == OutputMode.Mix, time);
            if (mediaNotes is not null)
            {
                var regie = regieModel = new RegieColumnModel(rundownSettings, mediaNotes, time, incidents)
                {
                    CurrentRundown = () => openRundown?.Id,
                    IsRehearsing = () => rehearsing,
                    // Un « Vu » répond à un vrai message de la régie : il reste actif en répétition (ADR-80).
                    Acknowledge = () => regieSync?.Acknowledge()
                };
                cartridgeTimer.Tick += (_, _) =>
                {
                    regie.Refresh();
                    if (regieSync is { } sync)
                        regie.ShowRegie(sync.Current);
                };
            }
            cartridgeTimer.Tick += (_, _) => model.Refresh();
            if (airBuffer is { } air)
                cartridgeTimer.Tick += (_, _) => air.Refresh();
            cartridgeStart = StartCartridgesAsync(model);
            if (recorder is { } quick)
            {
                quick.LoadIntoCartridge = async mediaId =>
                {
                    await cartridgeStart;
                    return await model.LoadFirstFreeAsync(mediaId);
                };
                cartridgeTimer.Tick += (_, _) => quick.Refresh();
            }
        }
        return cartridgeModel;
    }

    private async Task StartCartridgesAsync(CartridgeViewModel model)
    {
        await model.LoadAsync();
        if (recorder is { } quick)
            await quick.LoadAsync();
        if (regieModel is { } regie)
            await regie.LoadAsync(lifetime.Token);
        cartridgeTimer.Start();
    }

    /// <summary>Dernier titre lancé sur A/B : sa note animateur (MED-14) s'affiche dans la colonne régie.</summary>
    private void PublishRegieTitle(RundownRow? current)
    {
        if (regieModel is { } regie && current?.Display is { MediaId: long id } display)
            _ = regie.SetCurrentTitleAsync(id, display.Title, display.Artist, lifetime.Token);
    }

    /// <summary>
    /// ANI-07 : élément en cours comparé à sa durée prévue. ANI-08 : fin imposée contre la fin estimée du conducteur, avec
    /// la durée des lignes à couper qui doivent encore passer (même calcul que OnAir-Desk).
    /// </summary>
    private void PublishRegieTiming(RundownPlayback? playback, RundownSchedule schedule, RundownEstimate end, DateTimeOffset now)
    {
        if (regieModel is not { } regie)
            return;
        regie.ShowSequence(playback is { Position: { } position } current
            ? SequenceTiming.Sequence(current.Entry.Duration, position, current.Speed) : null);
        if (openRundown?.TargetEndAt is not { } target)
        {
            regie.ShowEnd(null);
            return;
        }
        var cuttable = TimeSpan.Zero;
        for (int i = rundownNext; i < rundownRows.Count; i++)
        {
            if (rundownRows[i].Priority == RundownPriority.CutCandidate && !schedule.Upcoming[i - rundownNext].Skipped)
                cuttable += rundownRows[i].Duration;
        }
        regie.ShowEnd(SequenceTiming.Backtime(target, now, end.At, cuttable));
    }

    /// <summary>Écrit les notes en attente à la fermeture, hors du contexte de l'interface (pas d'attente circulaire).</summary>
    private void FlushRegieNotes()
    {
        if (regieModel is { } regie)
            Task.Run(() => regie.FlushAsync(CancellationToken.None)).Wait(TimeSpan.FromSeconds(3));
    }

    internal Task EnsureCartridgesStarted()
    {
        EnsureCartridges();
        return cartridgeStart!;
    }

    internal CartridgeWindow ShowCartridges()
    {
        var model = EnsureCartridges();
        if (cartridgeWindow is null)
        {
            cartridgeWindow = new CartridgeWindow(model, createCartridgePicker, bannerModel, explorerDrop, regieModel, recorder,
                airBuffer,
                createAirReplay is null ? null : ShowAirReplay)
            { Owner = this };
            shortcuts.Attach(cartridgeWindow);
            cartridgeWindow.ExplorerImported += () => library?.RefreshCatalog();
            layout?.Register(StudioModule.Cartridges, cartridgeWindow);
            cartridgeWindow.Closed += (_, _) => cartridgeWindow = null;
        }
        if (!cartridgeWindow.IsVisible)
            cartridgeWindow.Show();
        if (cartridgeWindow.WindowState == WindowState.Minimized)
            cartridgeWindow.WindowState = WindowState.Normal;
        cartridgeWindow.Activate();
        return cartridgeWindow;
    }
}

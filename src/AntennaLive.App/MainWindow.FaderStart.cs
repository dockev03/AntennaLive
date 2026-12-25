using System.Windows.Media;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class MainWindow
{
    private readonly FaderStartService faderStart;
    private readonly MicOnAir micOnAir;
    private RundownAudio? faderLaunch;

    /// <summary>Le moteur a déjà obéi au fader (X32-02) : la fenêtre met à jour l'armement de la suite et l'affichage.</summary>
    private void ApplyFaderEvents()
    {
        while (faderStart.TryTakeEvent(out var moved))
        {
            ObserveRundownStarts(); // Un enchaînement déjà parti change le titre à l'antenne.
            switch (moved.Action)
            {
                case DeckFaderAction.Launched when rundownSource == moved.Audio:
                    ArmAfterFader();
                    break;
                case DeckFaderAction.Launched:
                    faderLaunch = moved.Audio;
                    break;
                case DeckFaderAction.StartedPrepared:
                    ShowPreparedStarted((int)moved.Deck);
                    break;
                case DeckFaderAction.Stopped when IsRundownSource(moved.Deck):
                    DisarmRundown();
                    break;
                case DeckFaderAction.Resumed or DeckFaderAction.Played when IsRundownSource(moved.Deck):
                    ArmAfterFader();
                    break;
            }
        }
    }

    private bool IsRundownSource(PlayerId deck) =>
        rundownSource is { } source && source.Deck == deck && SnapshotFor(source).Display is not null;

    private void ArmAfterFader()
    {
        faderLaunch = null;
        adBreakChained = CurrentRowIsAdBreak;
        rundownArmed = rundownMode != RundownMode.Manual;
    }

    /// <summary>Prépare ce que chaque fader peut lancer, avec les mêmes règles que le bouton Lecture du lecteur.</summary>
    private void PublishFaderPlans()
    {
        if (rundownSuspended || output.Mode == OutputMode.Offline)
        {
            faderStart.ClearPlans();
            return;
        }
        for (var deck = PlayerId.DeckA; deck <= PlayerId.DeckB; deck++)
        {
            RundownLaunch? launch = null;
            if (NextRundownRow is { Audio: { } audio, Failed: false } && audio.Deck == deck && loadingIndex is not (0 or 1) &&
                !AdBreakTooEarly(NextTrackIndex))
            {
                bool currentOnDeck = rundownSource is { } source && SnapshotFor(source).Display is not null;
                launch = new RundownLaunch(currentOnDeck ? rundownSource : null, audio,
                    currentOnDeck ? rundownRows[rundownNext - 1].Transition : RundownTransition.Auto, true);
            }
            // Un son d'écran arrêté reste chargé sur son lecteur : il ne repart pas (POR-17).
            bool free = !RundownOwnsDecks && loadingIndex != (int)deck && players[deck].Snapshot.Display?.AdBreak is null;
            faderStart.SetPlan(deck, new DeckFaderPlan(launch, free && players[deck].HasNext, free));
        }
    }

    private void ShowFader(DeckView view, PlayerId deck, bool playing)
    {
        var label = faderStart.Describe(deck);
        view.Fader.Text = label.Text;
        view.Fader.Foreground = playing && label.IsLow ? Brushes.Orange : Brushes.LightSteelBlue;
    }
}

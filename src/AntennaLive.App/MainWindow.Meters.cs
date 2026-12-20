using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Vumètres de la fenêtre principale (AUD-08) : lecteurs A et B, programme en mixage interne.</summary>
public partial class MainWindow
{
    private MeterBallistics deckALevel = null!;
    private MeterBallistics deckBLevel = null!;
    private MeterBallistics programLevel = null!;

    private void InitializeMeters()
    {
        deckALevel = new(players[PlayerId.DeckA].Levels, time);
        deckBLevel = new(players[PlayerId.DeckB].Levels, time);
        programLevel = new(players.ProgramLevels, time);
    }

    private void RefreshMeters()
    {
        DeckA.Meter.Reading = deckALevel.Update();
        DeckB.Meter.Reading = deckBLevel.Update();
        var program = programLevel.Update();
        ProgramMeter.Reading = program;
        ProgramPanel.Visibility = output.Mode == OutputMode.Mix ? Visibility.Visible : Visibility.Collapsed;
        Saturation.Visibility = program.Clipped ? Visibility.Visible : Visibility.Hidden;
        RefreshLimiterBadge();
    }
}

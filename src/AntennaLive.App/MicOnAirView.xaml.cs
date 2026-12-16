using System.Windows.Controls;
using System.Windows.Threading;

namespace AntennaLive.App;

/// <summary>Bandeau ON AIR micro (X32-04), commun aux fenêtres. Son contexte est le <see cref="MicOnAir"/> partagé.</summary>
public partial class MicOnAirView : UserControl
{
    public MicOnAirView()
    {
        InitializeComponent();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => (DataContext as MicOnAir)?.Refresh();
        Loaded += (_, _) => timer.Start();
        Unloaded += (_, _) => timer.Stop();
    }
}

using System.Windows;

namespace AntennaLive.App;

internal enum ReleaseChoice { Cancel, Finish, Stop }

/// <summary>Rendre l'antenne pendant un écran publicitaire (POR-18) : le finir d'abord, l'arrêter, ou garder l'antenne.</summary>
public partial class ReleaseDialog : Window
{
    public ReleaseDialog() => InitializeComponent();

    internal ReleaseChoice Choice { get; private set; }

    private void FinishClick(object sender, RoutedEventArgs e) => Choose(ReleaseChoice.Finish);

    private void StopClick(object sender, RoutedEventArgs e) => Choose(ReleaseChoice.Stop);

    private void Choose(ReleaseChoice choice)
    {
        Choice = choice;
        DialogResult = true;
    }
}

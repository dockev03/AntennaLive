using System.Windows;
using System.Windows.Input;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Remplacement rapide d'une ligne du conducteur (CON-25) : choix d'un titre parmi les propositions.</summary>
public partial class ReplaceTrackDialog : Window
{
    private readonly ReplaceTrackModel model;
    private readonly Func<MediaItem, Task<string>> preview;
    private readonly Func<Task<string>> stopPreview;

    internal ReplaceTrackDialog(ReplaceTrackModel model, Func<MediaItem, Task<string>> preview, Func<Task<string>> stopPreview)
    {
        InitializeComponent();
        DataContext = this.model = model;
        this.preview = preview;
        this.stopPreview = stopPreview;
        Loaded += (_, _) => ProposalGrid.Focus();
        Closed += async (_, _) =>
        {
            model.Close();
            await stopPreview();
        };
    }

    internal TrackProposal? Choice { get; private set; }

    private async void PflClick(object sender, RoutedEventArgs e)
    {
        if (model.Selected is { } proposal)
            PflStatus.Text = await preview(proposal.Media);
    }

    private async void PflStopClick(object sender, RoutedEventArgs e) => PflStatus.Text = await stopPreview();

    private void ProposalDoubleClick(object sender, MouseButtonEventArgs e) => ReplaceClick(sender, e);

    private void ReplaceClick(object sender, RoutedEventArgs e)
    {
        if (model.Selected is not { } proposal)
            return;
        Choice = proposal;
        DialogResult = true;
    }
}

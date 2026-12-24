using System.Globalization;
using System.Windows;

namespace AntennaLive.App;

public partial class PortalWindow : Window
{
    private readonly PortalService service;
    private readonly PortalPreferences preferences;
    private readonly PortalReporter? reporter;
    private readonly CancellationTokenSource lifetime = new();

    internal PortalWindow(PortalService service, PortalPreferences preferences, PortalReporter? reporter = null)
    {
        this.service = service;
        this.preferences = preferences;
        this.reporter = reporter;
        InitializeComponent();
        Address.Text = preferences.Current.Address?.AbsoluteUri ?? "";
        service.Changed += QueueRefresh;
        Refresh();
    }

    private void QueueRefresh() => Dispatcher.InvokeAsync(Refresh);

    private void Refresh()
    {
        var snapshot = service.Snapshot;
        var (_, label, detail) = StudioBannerModel.PortalLight(snapshot);
        State.Text = label;
        Detail.Text = detail;
        Station.Text = snapshot.StationName.Length > 0
            ? string.Format(CultureInfo.CurrentCulture, PortalText.Station, snapshot.StationName) : "";
        LastSync.Text = string.Format(CultureInfo.CurrentCulture, PortalText.LastSync,
            snapshot.LastSync?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? PortalText.Never);
        Sounds.Text = PortalText.Sounds(snapshot);
        Plays.Text = PortalText.Plays(snapshot);
        ElsewhereNote.Text = PortalText.Elsewhere(snapshot.Plays.Elsewhere, snapshot.Markers.Elsewhere);
        Elsewhere.Visibility = snapshot.Plays.Elsewhere + snapshot.Markers.Elsewhere > 0 && reporter is not null && preferences.Current.IsPaired
            ? Visibility.Visible : Visibility.Collapsed;
        Clock.Text = snapshot is { Drift: not ClockDrift.None, ClockOffset: { } offset } ? PortalText.ClockGap(offset) : "";
        Dissociate.IsEnabled = preferences.Current.IsPaired;
    }

    private async void PairClick(object sender, RoutedEventArgs e)
    {
        await RunAsync(async token =>
        {
            var outcome = await service.PairAsync(Address.Text, Code.Text, token);
            if (outcome == PortalPairOutcome.Paired)
            {
                Code.Clear();
                Address.Text = preferences.Current.Address!.AbsoluteUri;
            }
            Note.Text = PortalText.Outcome(outcome);
        });
    }

    private async void DissociateClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, PortalText.ConfirmDissociate, PortalText.Title, MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        await RunAsync(async token =>
        {
            await service.DissociateAsync(token);
            Note.Text = "";
        });
    }

    private async void SendPlaysClick(object sender, RoutedEventArgs e) => await RunAsync(reporter!.RedirectAsync);

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        Editor.IsEnabled = false;
        var token = lifetime.Token;
        try
        {
            await action(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Note.Text = Strings.SaveError; }
        finally
        {
            Editor.IsEnabled = true;
            Refresh();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        service.Changed -= QueueRefresh;
        Code.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}

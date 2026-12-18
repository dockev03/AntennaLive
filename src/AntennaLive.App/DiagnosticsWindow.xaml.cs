using System.IO;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class DiagnosticsWindow : Window
{
    private readonly StudioPlayers players;
    private readonly StudioOutput output;
    private readonly SupportArchive archive;
    private readonly Func<bool> isOffAir;
    private readonly CancellationTokenSource lifetime = new();

    internal DiagnosticsWindow(StudioPlayers players, StudioOutput output, SupportArchive archive,
        IEnumerable<string> sources, Func<bool> isOffAir)
    {
        this.players = players;
        this.output = output;
        this.archive = archive;
        this.isOffAir = isOffAir;
        InitializeComponent();
        Source.ItemsSource = sources;
        Source.SelectedIndex = 0;
        Loaded += async (_, _) => await RefreshWindowsAsync();
        Activated += (_, _) => UpdatePair();
    }

    protected override void OnClosed(EventArgs e)
    {
        output.StopOutputTest();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs e)
    {
        output.StopOutputTest();
        UpdatePair();
        ToneStatus.Text = "";
    }

    internal void UpdatePair()
    {
        if (Source.SelectedIndex >= 0)
        {
            int left = players.Routing[(PlayerId)Source.SelectedIndex];
            Pair.Text = string.Format(DiagnosticsText.Pair, left, left + 1);
        }
    }

    private void LeftClick(object sender, RoutedEventArgs e) => RunTest(false);
    private void RightClick(object sender, RoutedEventArgs e) => RunTest(true);

    private void StopClick(object sender, RoutedEventArgs e)
    {
        output.StopOutputTest();
        ToneStatus.Text = DiagnosticsText.Stopped;
    }

    private void RunTest(bool right)
    {
        if (!isOffAir() || output.Mode != OutputMode.XUsb || Source.SelectedIndex < 0)
        {
            ToneStatus.Text = DiagnosticsText.Blocked;
            return;
        }

        var route = players.Routing;
        var id = (PlayerId)Source.SelectedIndex;
        int usb = route[id] + (right ? 1 : 0);
        if (MessageBox.Show(this, string.Format(DiagnosticsText.Confirm, usb), DiagnosticsText.OutputTitle,
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        ToneStatus.Text = isOffAir() && output.TryStartOutputTest(route, id, right)
            ? string.Format(DiagnosticsText.Sent, usb) : DiagnosticsText.Blocked;
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshWindowsAsync();

    private async Task RefreshWindowsAsync()
    {
        RefreshButton.IsEnabled = false;
        WindowsStatus.Text = DiagnosticsText.Loading;
        var token = lifetime.Token;
        try
        {
            var snapshot = await WindowsAudioDiagnostics.ReadAsync(token);
            token.ThrowIfCancellationRequested();
            WindowsStatus.Text = string.Join(Environment.NewLine,
                Row(DiagnosticsText.Scheme, snapshot.Scheme),
                Row(DiagnosticsText.PowerAc, Label(snapshot.AcMode)),
                Row(DiagnosticsText.PowerDc, Label(snapshot.DcMode)),
                Row(DiagnosticsText.UsbAc, Usb(snapshot.UsbAc)),
                Row(DiagnosticsText.UsbDc, Usb(snapshot.UsbDc)),
                Row(DiagnosticsText.Priority, Label(snapshot.Priority)),
                Row(DiagnosticsText.Mmcss, "Pro Audio"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { RefreshButton.IsEnabled = true; }

        static string Row(string label, string? value) => $"{label} · {value ?? DiagnosticsText.Unavailable}";
        static string? Label<T>(T? value) where T : struct, Enum =>
            value is { } known ? DiagnosticsText.Get(known.ToString()) : null;
        static string? Usb(bool? value) => value switch
        {
            true => DiagnosticsText.Enabled,
            false => DiagnosticsText.Disabled,
            null => null
        };
    }

    private async void ExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            FileName = "AntennaLive-support.zip",
            Filter = DiagnosticsText.ZipFilter,
            DefaultExt = ".zip"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        ExportButton.IsEnabled = false;
        ExportStatus.Text = DiagnosticsText.Exporting;
        var token = lifetime.Token;
        try
        {
            if (!string.Equals(Path.GetExtension(dialog.FileName), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new IOException();
            await archive.ExportAsync(dialog.FileName, output.Mode, output.IsFallback, players.Routing, token);
            ExportStatus.Text = DiagnosticsText.Exported;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExportStatus.Text = DiagnosticsText.ExportError;
        }
        finally { ExportButton.IsEnabled = true; }
    }
}

using System.Resources;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AntennaLive.Audio;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class MainWindow : Window
{
    private readonly StudioPlayers players;
    private readonly StudioOutput output;
    private readonly RoutingSettings settings;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };
    private readonly ComboBox[] pairs = new ComboBox[RoutingMatrix.PlayerCount];
    private readonly TextBlock[] labels = new TextBlock[RoutingMatrix.PlayerCount];
    private readonly string?[] files = new string?[RoutingMatrix.PlayerCount];

    public MainWindow(StudioPlayers players, StudioOutput output, RoutingSettings settings)
    {
        InitializeComponent();
        this.players = players;
        this.output = output;
        this.settings = settings;
        timer.Tick += (_, _) => Refresh();
    }

    private Player SelectedPlayer => players[(PlayerId)SourcePicker.SelectedIndex];

    internal async Task LoadRoutingAsync(CancellationToken token)
    {
        if (!await settings.LoadAsync(token))
        {
            Connect.IsEnabled = false;
            RoutingStatus.Text = Strings.InvalidRouting;
        }

        string[] names = [
            string.Format(Strings.Deck, 'A'), string.Format(Strings.Deck, 'B'),
            .. "ABCD".Select(letter => string.Format(Strings.Wall, letter)),
            .. Enumerable.Range(1, 8).Select(number => string.Format(Strings.Cartridge, number)),
            Strings.Preview
        ];
        string[] choices = Enumerable.Range(0, RoutingMatrix.ChannelCount / 2)
            .Select(i => string.Format(Strings.Pair, 2 * i + 1, 2 * i + 2)).ToArray();
        for (int i = 0; i < names.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 4, 2) };
            var pair = new ComboBox { ItemsSource = choices, Width = 96, SelectedIndex = players.Routing[(PlayerId)i] / 2 };
            AutomationProperties.SetName(pair, names[i]);
            pair.SelectionChanged += (_, _) =>
            {
                RoutingStatus.Foreground = Brushes.Wheat;
                RoutingStatus.Text = Strings.Unsaved;
            };
            DockPanel.SetDock(pair, Dock.Right);
            row.Children.Add(pairs[i] = pair);
            row.Children.Add(labels[i] = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center });
            Routes.Children.Add(row);
        }
        SourcePicker.ItemsSource = names;
        SourcePicker.SelectedIndex = 0;
    }

    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        Routes.IsEnabled = Apply.IsEnabled = false;
        RoutingStatus.Foreground = Brushes.LightSalmon;
        try
        {
            var matrix = new RoutingMatrix(pairs.Select(pair => 2 * pair.SelectedIndex + 1).ToArray());
            await settings.SaveAsync(matrix, lifetime.Token);
            Connect.IsEnabled = true;
            RoutingStatus.Foreground = Brushes.Turquoise;
            RoutingStatus.Text = Strings.Saved;
        }
        catch (ArgumentException) { RoutingStatus.Text = Strings.Duplicate; }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { RoutingStatus.Text = Strings.SaveError; }
        finally
        {
            Routes.IsEnabled = Apply.IsEnabled = true;
        }
    }

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        Connection.IsEnabled = false;
        Error.Text = "";
        bool direct = sender == Backup;
        try
        {
            await output.StartAsync(direct, lifetime.Token);
            if (lifetime.IsCancellationRequested)
                return;
            bool asio = output.Mode == OutputMode.XUsb;
            Status.Text = asio ? Strings.Online : direct ? Strings.Wasapi : Strings.Fallback;
            Status.Foreground = asio ? Brushes.Turquoise : Brushes.Wheat;
            if (!asio)
                SourcePicker.SelectedIndex = 0;
            SourcePicker.IsEnabled = asio;
            Connection.Visibility = Visibility.Collapsed;
            Transport.Visibility = Visibility.Visible;
            timer.Start();
            Refresh();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Error.Text = Strings.DeviceError; }
        finally
        {
            Connection.IsEnabled = true;
        }
    }

    private void DisconnectClick(object sender, RoutedEventArgs e) => Disconnect(false);

    private async void Disconnect(bool lost)
    {
        timer.Stop();
        Transport.Visibility = Visibility.Collapsed;
        Status.Text = Strings.Status;
        Status.Foreground = Brushes.LightSteelBlue;
        Error.Text = lost ? Strings.DeviceError : "";
        foreach (var label in labels)
            label.Foreground = Brushes.White;
        try
        {
            await output.StopAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Error.Text = Strings.DeviceError; }
        Connection.Visibility = Visibility.Visible;
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourcePicker.SelectedIndex < 0)
            return;
        FileName.Text = files[SourcePicker.SelectedIndex] ?? Strings.Empty;
        Error.Text = "";
        if (timer.IsEnabled)
            Refresh();
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Strings.Filter };
        if (dialog.ShowDialog(this) != true || !timer.IsEnabled)
            return;

        int index = SourcePicker.SelectedIndex;
        Open.IsEnabled = false;
        Error.Text = "";
        try
        {
            await players[(PlayerId)index].LoadAsync(dialog.FileName, lifetime.Token);
            files[index] = dialog.SafeFileName;
            if (index == SourcePicker.SelectedIndex)
                FileName.Text = dialog.SafeFileName;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Error.Text = Strings.FileError; }
        finally
        {
            Open.IsEnabled = true;
        }
    }

    private void PlayClick(object sender, RoutedEventArgs e) => Report(SelectedPlayer.TryPlay());
    private void PauseClick(object sender, RoutedEventArgs e) => Report(SelectedPlayer.TryPause());
    private void StopClick(object sender, RoutedEventArgs e) => Report(SelectedPlayer.TryStop());
    private void Report(bool accepted) => Error.Text = accepted ? "" : Strings.Busy;

    private void Refresh()
    {
        if (output.Mode == OutputMode.Offline)
        {
            Disconnect(true);
            return;
        }

        for (int i = 0; i < labels.Length; i++)
        {
            bool active = players[(PlayerId)i].Snapshot.State is PlayerState.Playing or PlayerState.Ending;
            var color = active ? Brushes.Turquoise : Brushes.White;
            if (labels[i].Foreground != color)
                labels[i].Foreground = color;
        }

        var snapshot = SelectedPlayer.Snapshot;
        bool playing = snapshot.State is PlayerState.Playing or PlayerState.Ending;
        Play.IsEnabled = !playing && snapshot.State != PlayerState.Empty;
        Pause.IsEnabled = playing;
        Stop.IsEnabled = playing || snapshot.State is PlayerState.Paused or PlayerState.Played;
        Time.Text = string.Format(Strings.Progress, snapshot.Position, snapshot.Duration);
        if (snapshot.DecodeFailed)
            Error.Text = Strings.FileError;
    }

    protected override void OnClosed(EventArgs e)
    {
        timer.Stop();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}

public static class Strings
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.Strings", typeof(Strings).Assembly);
    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Status => Resources.GetString(nameof(Status))!;
    public static string Online => Resources.GetString(nameof(Online))!;
    public static string Connect => Resources.GetString(nameof(Connect))!;
    public static string Open => Resources.GetString(nameof(Open))!;
    public static string Play => Resources.GetString(nameof(Play))!;
    public static string Pause => Resources.GetString(nameof(Pause))!;
    public static string Stop => Resources.GetString(nameof(Stop))!;
    public static string Filter => Resources.GetString(nameof(Filter))!;
    public static string Progress => Resources.GetString(nameof(Progress))!;
    public static string DeviceError => Resources.GetString(nameof(DeviceError))!;
    public static string FileError => Resources.GetString(nameof(FileError))!;
    public static string Busy => Resources.GetString(nameof(Busy))!;
    public static string StartError => Resources.GetString(nameof(StartError))!;
    public static string Backup => Resources.GetString(nameof(Backup))!;
    public static string Disconnect => Resources.GetString(nameof(Disconnect))!;
    public static string Fallback => Resources.GetString(nameof(Fallback))!;
    public static string Wasapi => Resources.GetString(nameof(Wasapi))!;
    public static string Matrix => Resources.GetString(nameof(Matrix))!;
    public static string Pairs => Resources.GetString(nameof(Pairs))!;
    public static string Apply => Resources.GetString(nameof(Apply))!;
    public static string Deck => Resources.GetString(nameof(Deck))!;
    public static string Wall => Resources.GetString(nameof(Wall))!;
    public static string Cartridge => Resources.GetString(nameof(Cartridge))!;
    public static string Preview => Resources.GetString(nameof(Preview))!;
    public static string Pair => Resources.GetString(nameof(Pair))!;
    public static string InvalidRouting => Resources.GetString(nameof(InvalidRouting))!;
    public static string Duplicate => Resources.GetString(nameof(Duplicate))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string Saved => Resources.GetString(nameof(Saved))!;
    public static string Unsaved => Resources.GetString(nameof(Unsaved))!;
    public static string Empty => Resources.GetString(nameof(Empty))!;
}

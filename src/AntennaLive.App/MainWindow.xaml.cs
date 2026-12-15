using System.Resources;
using System.Windows;
using System.Windows.Threading;
using AntennaLive.Audio;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class MainWindow : Window
{
    private readonly Player player;
    private readonly WasapiOutput output;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };

    public MainWindow(Player player, WasapiOutput output)
    {
        InitializeComponent();
        this.player = player;
        this.output = output;
        timer.Tick += (_, _) => Refresh();
    }

    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        Connect.IsEnabled = false;
        Error.Text = "";
        try
        {
            await output.StartAsync(lifetime.Token);
            if (lifetime.IsCancellationRequested)
                return;
            timer.Start();
            Refresh();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            Error.Text = Strings.DeviceError;
        }
        finally
        {
            Connect.IsEnabled = true;
        }
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Strings.Filter };
        if (dialog.ShowDialog(this) != true)
            return;

        Open.IsEnabled = false;
        Error.Text = "";
        try
        {
            await player.LoadAsync(dialog.FileName, lifetime.Token);
            FileName.Text = dialog.SafeFileName;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            Error.Text = Strings.FileError;
        }
        finally
        {
            Open.IsEnabled = true;
        }
    }

    private void PlayClick(object sender, RoutedEventArgs e) => Report(player.TryPlay());
    private void PauseClick(object sender, RoutedEventArgs e) => Report(player.TryPause());
    private void StopClick(object sender, RoutedEventArgs e) => Report(player.TryStop());
    private void Report(bool accepted) => Error.Text = accepted ? "" : Strings.Busy;

    private void Refresh()
    {
        if (!output.IsOnline)
        {
            timer.Stop();
            player.TryPause();
            Status.Text = Strings.Status;
            Error.Text = Strings.DeviceError;
            Connect.Visibility = Visibility.Visible;
            Transport.Visibility = Visibility.Collapsed;
            return;
        }

        Status.Text = Strings.Online;
        Connect.Visibility = Visibility.Collapsed;
        Transport.Visibility = Visibility.Visible;
        var snapshot = player.Snapshot;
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
}

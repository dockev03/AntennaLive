using System.Windows;
using System.Windows.Media;
using AntennaLive.Audio;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class MainWindow
{
    private string? bannerColor;

    private void ConfigureDeck(DeckView view, PlayerId id, char letter)
    {
        int index = (int)id;
        var player = players[id];
        view.Heading.Text = string.Format(Strings.Deck, letter);
        view.LoadButton.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = Strings.Filter };
            if (dialog.ShowDialog(this) == true)
                await LoadFileAsync(index, dialog.FileName, new(dialog.SafeFileName), true);
        };
        view.LoadButton.PreviewDragOver += (_, e) =>
        {
            e.Effects = CanLoad(index) && e.Data.GetDataPresent(typeof(MediaRow))
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        view.LoadButton.PreviewDrop += async (_, e) =>
        {
            e.Handled = true;
            if (CanLoad(index) && e.Data.GetData(typeof(MediaRow)) is MediaRow row)
                await PreloadMediaAsync(index, row);
        };
        view.PlayButton.Click += (_, _) =>
        {
            if (player.Snapshot.State != PlayerState.Paused && player.HasNext)
            {
                if (loadingIndex != index)
                    StartPrepared(index);
            }
            else
                PlayCurrent(index);
        };
        view.PauseButton.Click += (_, _) => Report(player.TryPause());
        view.StopButton.Click += (_, _) => Report(player.TryStop());
    }

    private void PlayCurrent(int index)
    {
        var player = players[(PlayerId)index];
        bool resuming = player.Snapshot.State == PlayerState.Paused;
        bool accepted = player.TryPlay();
        Report(accepted);
        if (accepted && !resuming && index <= 1 && output.Mode == OutputMode.XUsb)
            SourcePicker.SelectedIndex = 1 - index;
    }

    private void RefreshRundown()
    {
        bool asio = output.Mode == OutputMode.XUsb;
        var a = players[PlayerId.DeckA].Snapshot;
        var b = asio ? players[PlayerId.DeckB].Snapshot : default;
        RefreshDeck(DeckA, PlayerId.DeckA, a, true, asio);
        RefreshDeck(DeckB, PlayerId.DeckB, b, asio, asio);

        var current = SelectOnAir(a, b);
        OnAirTitle.Text = current.Display?.Title ?? Strings.NoOnAirTitle;
        OnAirArtist.Text = current.Display?.Artist ?? "";
        OnAirTime.Text = current.Display is null ? "" : string.Format(Strings.OnAirTime,
            FormatTime(current.Duration - current.Remaining), FormatTime(current.Remaining));
        OnAirProgress.Value = current.Duration > TimeSpan.Zero
            ? 1 - current.Remaining / current.Duration : 0;
        OnAirIntro.Text = current.IntroRemaining is { } intro
            ? string.Format(Strings.IntroCountdown,
                FormatTime(TimeSpan.FromSeconds(Math.Ceiling(intro.TotalSeconds)), tenths: false))
            : "";
        string? color = current.Display?.CategoryColor;
        if (color != bannerColor)
        {
            bannerColor = color;
            OnAirBanner.BorderBrush = OnAirProgress.Foreground = CategoryBrush(color);
        }
    }

    internal static PlayerSnapshot SelectOnAir(PlayerSnapshot a, PlayerSnapshot b)
    {
        int Rank(PlayerSnapshot snapshot) => snapshot.StartOrder == 0 ? 0
            : IsPlaying(snapshot) ? 2 : snapshot.State == PlayerState.Paused ? 1 : 0;
        int rankA = Rank(a);
        int rankB = Rank(b);
        if (rankA == 0 && rankB == 0)
            return default;
        return rankA > rankB || (rankA == rankB && a.StartOrder > b.StartOrder) ? a : b;
    }

    private void RefreshDeck(DeckView view, PlayerId id, PlayerSnapshot snapshot, bool available, bool asio)
    {
        int index = (int)id;
        var player = players[id];
        bool playing = IsPlaying(snapshot);
        bool startNext = snapshot.State != PlayerState.Paused && preparedFiles[index] is not null;
        view.IsEnabled = available;
        view.Heading.Foreground = playing ? Brushes.Turquoise : Brushes.White;
        int channel = players.Routing[id] + 1;
        view.Route.Text = asio ? string.Format(Strings.XUsbPair, string.Format(Strings.Pair, channel, channel + 1))
            : id == PlayerId.DeckA ? Strings.WindowsRoute : "";
        view.TitleText.Text = snapshot.DecodeFailed ? Strings.FileError : snapshot.Display?.Title ?? Strings.Empty;
        view.Next.Text = preparedFiles[index] is { } next ? string.Format(Strings.Ready, next) : Strings.NoNext;
        view.LoadButton.IsEnabled = CanLoad(index);
        view.PlayButton.Content = startNext ? Strings.StartNext : Strings.Play;
        view.PlayButton.IsEnabled = loadingIndex != index &&
            (startNext || (!playing && snapshot.State != PlayerState.Empty));
        view.PauseButton.IsEnabled = playing;
        view.StopButton.IsEnabled = playing || snapshot.State is PlayerState.Paused or PlayerState.Played;
    }

    private static bool IsPlaying(PlayerSnapshot snapshot) => snapshot.State is PlayerState.Playing or PlayerState.Ending;

    private static string FormatTime(TimeSpan time, bool tenths = true)
    {
        int minutes = (int)time.TotalMinutes;
        return tenths ? $"{minutes}:{time.Seconds:00}.{time.Milliseconds / 100}" : $"{minutes}:{time.Seconds:00}";
    }

    private static Brush CategoryBrush(string? color) =>
        color is { Length: 7 } && color[0] == '#' && uint.TryParse(color.AsSpan(1),
            System.Globalization.NumberStyles.AllowHexSpecifier, null, out uint rgb)
            ? new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            : Brushes.Turquoise;
}

using System.Windows;
using System.Windows.Media;
using AntennaLive.Audio;
using AntennaLive.Core;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class MainWindow
{
    private string? bannerColor;
    private PlayerSnapshot lastOnAir;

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
            if (NextRundownRow?.Audio?.Deck == id && player.Snapshot.State != PlayerState.Paused)
                StartRundown();
            else if (!RundownOwnsDecks && player.Snapshot.State != PlayerState.Paused && player.HasNext)
            {
                if (loadingIndex != index)
                    StartPrepared(index);
            }
            else
                PlayCurrent(index);
        };
        view.PauseButton.Click += (_, _) => Report(player.TryPause());
        view.StopButton.Click += (_, _) => StopSource(index);
        // Boucle d'intro manuelle (MED-09) : marche sans X32, retombe au titre suivant.
        view.IntroLoopButton.Click += (_, _) => player.IntroHold.Manual = view.IntroLoopButton.IsChecked == true;
        // Varispeed (AUD-16) : même en lecture ; retour à 0 par le bouton ou d'un double-clic sur le curseur.
        view.SpeedSlider.ValueChanged += (_, e) =>
        {
            if (!showingSpeed)
                player.Speed = DeckSpeed.Speed(e.NewValue);
            view.SpeedValue.Text = DeckSpeed.Format(player.Speed);
        };
        view.SpeedReset.Click += (_, _) => ResetSpeed(view, player);
        view.MasterTempoButton.Click += (_, _) => player.MasterTempo = view.MasterTempoButton.IsChecked == true;
        view.SpeedSlider.MouseDoubleClick += (_, _) => ResetSpeed(view, player);
        ShowSpeed(view, player, PlayerState.Empty);
    }

    private bool showingSpeed;

    private void ResetSpeed(DeckView view, Player player)
    {
        player.Speed = 1;
        ShowSpeed(view, player, player.Snapshot.State);
    }

    /// <summary>Le lecteur fait foi : il repart à 0 à chaque nouveau titre. Le curseur suit, sauf pendant un geste.</summary>
    private void ShowSpeed(DeckView view, Player player, PlayerState state)
    {
        double percent = DeckSpeed.Percent(player.Speed);
        if (!view.SpeedSlider.IsMouseCaptureWithin && view.SpeedSlider.Value != percent)
        {
            showingSpeed = true;
            view.SpeedSlider.Value = percent;
            showingSpeed = false;
        }
        view.SpeedValue.Text = DeckSpeed.Format(player.Speed);
        bool locked = player.IsPlanSound(player.Snapshot.Display);
        view.SpeedPanel.IsEnabled = state != PlayerState.Empty && !locked;
        view.SpeedReset.IsEnabled = percent != 0;
        view.MasterTempoButton.IsChecked = player.MasterTempo;
    }

    private void PlayCurrent(int index)
    {
        var player = players[(PlayerId)index];
        bool resuming = player.Snapshot.State == PlayerState.Paused;
        if (!resuming && player.Snapshot.Display?.AdBreak is not null)
        {
            Error.Text = PortalText.Refusal(AdBreakRefusal.AlreadyStarted, airTaken: true);
            return;
        }
        if (!player.CanStartMedia(player.Snapshot.Display?.MediaId))
        {
            Error.Text = LibraryText.OutsideValidity;
            return;
        }
        bool accepted = player.TryPlay();
        Report(accepted);
        if (accepted && resuming && rundownSource?.Deck == (PlayerId)index)
        {
            rundownArmed = rundownMode != RundownMode.Manual;
            adBreakChained = CurrentRowIsAdBreak;
        }
        if (accepted && !resuming && index <= 1)
            SourcePicker.SelectedIndex = 1 - index;
    }

    private void RefreshRundown()
    {
        bool asio = output.Mode == OutputMode.XUsb;
        var a = players[PlayerId.DeckA].Snapshot;
        var b = players[PlayerId.DeckB].Snapshot;
        RefreshDeck(DeckA, PlayerId.DeckA, a, asio);
        RefreshDeck(DeckB, PlayerId.DeckB, b, asio);

        var current = SelectOnAir(a, b);
        OnAirTitle.Text = current.Display?.Title ?? Strings.NoOnAirTitle;
        OnAirArtist.Text = current.Display?.Artist ?? "";
        OnAirCover.MediaId = OnAirBpm.MediaId = current.State == PlayerState.Empty ? null : current.Display?.MediaId;
        // Écoulé et restant en temps réel à la vitesse du lecteur (AUD-16) ; la barre suit la position dans le titre.
        OnAirElapsed.Text = current.Display is null ? "" : FormatTime(current.Position / current.Speed);
        OnAirTime.Text = current.Display is null ? "" : string.Format(Strings.OnAirTime, FormatTime(current.Remaining));
        OnAirTime.Foreground = settingsWindow.RundownAlerts.Level(current.Remaining, IsPlaying(current)) switch
        {
            RundownAlertLevel.Red => Themed("ErrorBrush"),
            RundownAlertLevel.Orange => Themed("OrangeBrush"),
            _ => Themed("TextBrush")
        };
        OnAirProgress.Value = Progress(current);
        OnAirIntro.Text = current.IntroRemaining is { } intro
            ? string.Format(Strings.IntroCountdown,
                FormatTime(TimeSpan.FromSeconds(Math.Ceiling(intro.TotalSeconds)), tenths: false))
            : "";
        lastOnAir = current;
        ShowRundownStates(current);
        string? color = current.Display?.CategoryColor;
        if (color != bannerColor)
        {
            bannerColor = color;
            OnAirBanner.BorderBrush = OnAirProgress.Foreground = ThemeApplier.FromHex(color, Themed("AccentBrush"));
        }
    }

    /// <summary>Colore chaque ligne selon son état : jouée, en cours (avec progression), suivante, en attente.</summary>
    private void ShowRundownStates(PlayerSnapshot current)
    {
        bool live = current.Display is not null && (IsPlaying(current) || current.State == PlayerState.Paused);
        double progress = Progress(current);
        int next = NextTrackIndex;
        for (int i = 0; i < rundownRows.Count; i++)
        {
            var row = rundownRows[i];
            bool onAir = live && !row.IsPlayed && ReferenceEquals(row.Display, current.Display);
            row.State = row.IsPlayed ? RundownRowState.Played : onAir ? RundownRowState.OnAir
                : i == next ? RundownRowState.Next : RundownRowState.Queued;
            row.Progress = onAir ? progress : 0;
            row.AdBreakNotice = row.IsAdBreak && i >= rundownNext && !onAir ? AdBreakNotice(i) : "";
            row.IsOutsideValidity = !onAir && IsOutsideValidity(row);
        }
    }

    private static double Progress(PlayerSnapshot snapshot) =>
        snapshot.Duration > TimeSpan.Zero ? Math.Clamp(snapshot.Position / snapshot.Duration, 0, 1) : 0;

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

    private void RefreshDeck(DeckView view, PlayerId id, PlayerSnapshot snapshot, bool asio)
    {
        int index = (int)id;
        var player = players[id];
        bool playing = IsPlaying(snapshot);
        var queued = NextRundownRow is { Audio: { } audio } row && audio.Deck == id ? row : null;
        bool startNext = snapshot.State != PlayerState.Paused && (queued != null ||
            (!RundownOwnsDecks && preparedFiles[index] is not null));
        view.Heading.Foreground = playing ? Themed("AccentBrush") : Themed("TextBrush");
        int channel = players.Routing[id] + 1;
        view.Route.Text = asio ? string.Format(Strings.XUsbPair, string.Format(Strings.Pair, channel, channel + 1))
            : Strings.MixRoute;
        ShowFader(view, id, playing);
        var artist = snapshot.DecodeFailed ? null : snapshot.Display?.Artist;
        view.ArtistText.Text = artist ?? "";
        view.ArtistText.Visibility = string.IsNullOrWhiteSpace(artist) ? Visibility.Collapsed : Visibility.Visible;
        view.CoverCorner.MediaId = view.BpmCorner.MediaId =
            snapshot.State == PlayerState.Empty || snapshot.DecodeFailed ? null : snapshot.Display?.MediaId;
        view.TitleText.Text = snapshot.DecodeFailed ? Strings.FileError : snapshot.Display?.Title ?? Strings.Empty;
        var next = queued?.Display.Title ?? preparedFiles[index];
        view.Next.Text = next is null ? Strings.NoNext : string.Format(Strings.Ready, next);
        view.LoadButton.IsEnabled = CanLoad(index);
        view.PlayButton.Content = startNext ? Strings.StartNext : Strings.Play;
        view.PlayButton.IsEnabled = loadingIndex != index &&
            (startNext || (!playing && snapshot.State != PlayerState.Empty &&
                (!RundownOwnsDecks || snapshot.State == PlayerState.Paused)));
        view.PauseButton.IsEnabled = playing;
        view.StopButton.IsEnabled = playing || snapshot.State is PlayerState.Paused or PlayerState.Played;
        ShowIntroLoop(view, player, snapshot);
        ShowSpeed(view, player, snapshot.State);
        deckWaveforms[index].Update(snapshot);
    }

    private void ShowIntroLoop(DeckView view, Player player, PlayerSnapshot snapshot)
    {
        bool manual = player.IntroHold.Manual;
        view.IntroLoopButton.Visibility = snapshot.CanLoopIntro || manual ? Visibility.Visible : Visibility.Collapsed;
        view.IntroLoopButton.IsChecked = manual;
        view.IntroLoopButton.Content = !manual && snapshot.MicLoop && players.MicOpen
            ? LoudnessText.IntroLoopMic : LoudnessText.IntroLoop;
    }

    private static bool IsPlaying(PlayerSnapshot snapshot) => snapshot.State is PlayerState.Playing or PlayerState.Ending;

    private static string FormatTime(TimeSpan time, bool tenths = true)
    {
        int minutes = (int)time.TotalMinutes;
        return tenths ? $"{minutes}:{time.Seconds:00}.{time.Milliseconds / 100}" : $"{minutes}:{time.Seconds:00}";
    }
}

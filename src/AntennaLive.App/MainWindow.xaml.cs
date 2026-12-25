using System.Resources;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Microsoft.Win32;

namespace AntennaLive.App;

public partial class MainWindow : Window
{
    private readonly StudioPlayers players;
    private readonly StudioOutput output;
    private readonly StudioPreview preview;
    private readonly RoutingSettings settings;
    private readonly FadePreferences fadePreferences;
    private readonly Func<LibraryWindow> createLibrary;
    private readonly MediaRepository? mediaRepository;
    private readonly MediaNoteRepository? mediaNotes;
    private readonly IncidentNoteRepository? incidents;
    private readonly ExplorerMediaDrop? explorerDrop;
    private readonly CategoryRepository? categories;
    private readonly TimeProvider time;
    private LibraryWindow? library;
    private readonly CartWallRepository cartWallPages;
    private readonly CartridgeRepository cartridgeSlots;
    private readonly Func<CartridgePickerViewModel> createCartridgePicker;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.0 / 30) };
    private readonly DispatcherTimer estimatesTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ComboBox[] pairs = new ComboBox[RoutingMatrix.PlayerCount];
    private readonly TextBlock[] labels = new TextBlock[RoutingMatrix.PlayerCount];
    private readonly string?[] files = new string?[RoutingMatrix.PlayerCount];
    private readonly string?[] preparedFiles = new string?[RoutingMatrix.PlayerCount];
    private int loadingIndex = -1;
    private readonly DeckWaveform[] deckWaveforms;

    public MainWindow(StudioPlayers players, StudioOutput output, RoutingSettings settings, FadePreferences fadePreferences,
        Func<LibraryWindow> createLibrary, IClock rundownClock, SettingRepository rundownSettings,
        CartWallRepository cartWallPages, CartridgeRepository cartridgeSlots, Func<CartridgePickerViewModel> createCartridgePicker,
        X32StatusViewModel x32Status, Func<X32Window> createX32Window, FaderStartService faderStart, MicOnAir micOnAir,
        ScreenLayoutService? layout = null, IBackupSource? backup = null, TimeProvider? time = null,
        StationIdentity? station = null, RundownStore? rundownStore = null, AsRunRepository? asRun = null,
        AsRunService? asRunService = null, MediaRepository? media = null, ExplorerMediaDrop? explorerDrop = null,
        CategoryRepository? categories = null, MediaNoteRepository? mediaNotes = null,
        IncidentNoteRepository? incidents = null)
    {
        InitializeComponent();
        mediaRepository = media;
        this.mediaNotes = mediaNotes;
        this.incidents = incidents;
        this.explorerDrop = explorerDrop;
        this.categories = categories;
        deckWaveforms = [new(DeckA.Wave, media, lifetime.Token), new(DeckB.Wave, media, lifetime.Token)];
        InitializeAsRun(asRun, asRunService, rundownClock);
        ConfirmRundown = ShowConfirmation;
        AskRundownItem = ShowItemDialog;
        AskFixedTime = ShowFixedTimeDialog;
        AskPdfPath = ShowPdfDialog;
        AskReplacement = ShowReplaceDialog;
        AskFit = ShowFitDialog;
        PrintRundownPages = PrintPages;
        InitializeLayout(layout);
        this.faderStart = faderStart;
        this.micOnAir = micOnAir;
        this.cartWallPages = cartWallPages;
        this.cartridgeSlots = cartridgeSlots;
        this.createCartridgePicker = createCartridgePicker;
        this.createX32Window = createX32Window;
        X32Indicator.DataContext = x32Status;
        this.players = players;
        this.output = output;
        preview = new StudioPreview(output);
        this.settings = settings;
        this.fadePreferences = fadePreferences;
        this.createLibrary = createLibrary;
        this.rundownClock = rundownClock;
        this.rundownSettings = rundownSettings;
        this.time = time ?? TimeProvider.System;
        InitializeMeters();
        InitializePanic(backup, this.time, station, x32Status);
        InitializeShortcuts();
        InitializeRundownFile(rundownStore);
        InitializeRehearsal();
        ShowRundownAlerts();
        RefreshRundownEstimates();
        ConfigureDeck(DeckA, PlayerId.DeckA, 'A');
        ConfigureDeck(DeckB, PlayerId.DeckB, 'B');
        timer.Tick += (_, _) => Refresh();
        RundownList.ItemsSource = rundownRows;
        RundownList.SelectionChanged += RundownSelectionChanged;
        GridDrag.EnableTouch(RundownList, GetRundownDragRow, (row, screen) =>
        {
            if (DropIndex(RundownList.PointFromScreen(screen)) is { } index)
                DropRundownRow(row, index);
        });
        RundownModePicker.SelectedIndex = 0;
        ShowRundownMode();
        RundownModePicker.SelectionChanged += RundownModeChanged;
        estimatesTimer.Tick += (_, _) =>
        {
            players.SynchronizeMediaValidity();
            RefreshRundownEstimates();
            RefreshAdBreaks();
        };
        estimatesTimer.Start();
    }

    private void LibraryClick(object sender, RoutedEventArgs e)
    {
        if (library is null)
        {
            library = createLibrary();
            library.Owner = this;
            layout?.Register(StudioModule.Library, library);
            library.Preview = preview;
            library.RefreshStudioTags = RefreshStudioTagsAsync;
            library.MediaRelinked = OnMediaRelinkedAsync;
            library.AddToRundownRequested += AddToRundown;
            library.TrackTouchDropped += DropLibraryTouch;
            library.Closed += (_, _) => library = null;
            library.Show();
            RefreshHeadphones();
        }
        else
        {
            if (library.WindowState == WindowState.Minimized)
                library.WindowState = WindowState.Normal;
            library.Activate();
        }
    }

    private Task OnMediaRelinkedAsync(MediaItem track, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var button in cartWallModel?.Buttons ?? [])
            button.Relink(track);
        cartridgeModel?.Relink(track);

        int first = rundownRows.ToList().FindIndex(row => row.IsPlayable && row.Media.Id == track.Id &&
            !row.HasStarted && !row.IsPlayed);
        if (first >= 0)
            BeginRundownEdit(first);

        for (int i = 0; i < rundownRows.Count; i++)
        {
            var row = rundownRows[i];
            if (track.Portal is not null && row.IsPlayable && row.Media.Id == track.Id && !row.HasStarted && !row.IsPlayed)
            {
                // Préparée avec l'ancien fichier : à refaire. Un titre changé par le plan remplace la ligne.
                row.Audio?.Cancel();
                if (row.Audio?.Started != true)
                    row.Audio = null;
                if (row.Display.Title != track.Title || row.Display.Artist != track.Artist)
                {
                    var replaced = RundownRow.Restore(row.ToItem() with { Title = track.Title, Artist = track.Artist },
                        new MediaRow(track, new(null, "", "")));
                    replaced.CategoryBrush = row.CategoryBrush;
                    rundownRows[i] = replaced;
                    continue;
                }
            }
            row.Relink(track);
        }
        if (first >= 0)
            FinishRundownEdit(null);
        return Task.CompletedTask;
    }

    private async Task RefreshStudioTagsAsync(CancellationToken token)
    {
        if (mediaRepository is null)
            return;

        var buttons = cartWallModel?.Buttons ?? [];
        var cartridges = cartridgeModel?.Slots.ToArray() ?? [];
        var ids = buttons.Select(button => button.Slot?.MediaId)
            .Concat(cartridges.Select(cartridge => cartridge.Slot?.MediaId)).OfType<long>().Distinct().ToArray();
        if (ids.Length == 0)
            return;

        var tags = (await mediaRepository.FindAsync(ids, token)).ToDictionary(item => item.Id);
        foreach (var button in buttons)
        {
            if (button.Slot is { } slot && tags.TryGetValue(slot.MediaId, out var item))
                button.ShowTags(item.Title, item.Artist);
        }
        foreach (var cartridge in cartridges)
        {
            if (cartridge.Slot is { } slot && tags.TryGetValue(slot.MediaId, out var item))
                cartridge.ShowTags(item.Title, item.Artist);
        }
    }

    /// <summary>Pinceau du thème unique (PER-04) ; les fenêtres ne portent aucune couleur en dur.</summary>
    private Brush Themed(string key) => (Brush)FindResource(key);

    private Player SelectedPlayer => players[(PlayerId)SourcePicker.SelectedIndex];

    internal async Task LoadSettingsAsync(CancellationToken token)
    {
        await LoadLayoutAsync(token);
        await LoadRundownAlertsAsync(token);
        await LoadPanicFadeAsync(token);
        await LoadShortcutsAsync(token);
        await LoadDevicesAsync(token);
        await LoadSilenceAsync(token);
        await LoadLimiterAsync(token);
        await LoadBeatMixAsync(token);
        bool validFades = await fadePreferences.LoadAsync(token);
        ShowDefaults();
        if (!validFades)
            FadeStatus.Text = Strings.FadeLoadError;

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
                RoutingStatus.Foreground = Themed("WarningBrush");
                RoutingStatus.Text = Strings.Unsaved;
            };
            DockPanel.SetDock(pair, Dock.Right);
            row.Children.Add(pairs[i] = pair);
            row.Children.Add(labels[i] = new TextBlock { Text = names[i], VerticalAlignment = VerticalAlignment.Center });
            Routes.Children.Add(row);
        }
        SourcePicker.ItemsSource = names;
        SourcePicker.SelectedIndex = 0;
        await LoadRundownAsync(token);
    }

    private async void ApplyClick(object sender, RoutedEventArgs e)
    {
        Routes.IsEnabled = Apply.IsEnabled = false;
        RoutingStatus.Foreground = Themed("ErrorTextBrush");
        try
        {
            var matrix = new RoutingMatrix(pairs.Select(pair => 2 * pair.SelectedIndex + 1).ToArray());
            await settings.SaveAsync(matrix, lifetime.Token);
            diagnostics?.UpdatePair();
            Connect.IsEnabled = true;
            RoutingStatus.Foreground = Themed("AccentBrush");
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
        try
        {
            await output.StartAsync(sender == Backup, lifetime.Token);
            if (lifetime.IsCancellationRequested)
                return;
            bool asio = output.Mode == OutputMode.XUsb;
            Status.Text = asio ? Strings.Online : output.IsFallback ? Strings.MixFallback : Strings.Mix;
            Status.Foreground = !output.IsFallback ? Themed("AccentBrush") : Themed("WarningBrush");
            if (!output.IsAudible((PlayerId)SourcePicker.SelectedIndex))
                SourcePicker.SelectedIndex = 0;
            bannerModel.SetAudio(output.Mode, output.IsFallback);
            RefreshLatency();
            Connection.Visibility = Visibility.Collapsed;
            Transport.Visibility = Visibility.Visible;
            timer.Start();
            Refresh();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (ProgramDeviceMissingException ex) when (ex.DeviceName is not null)
        {
            Error.Text = string.Format(DeviceText.ProgramMissing, ex.DeviceName);
        }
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
        ResetSilence();
        panic.Dismiss();
        SuspendRundown();
        Transport.Visibility = Visibility.Collapsed;
        ProgramPanel.Visibility = Visibility.Collapsed;
        Status.Text = Strings.Status;
        Status.Foreground = Themed("MutedBrush");
        Error.Text = lost ? Strings.DeviceError : "";
        foreach (var label in labels)
            label.Foreground = Themed("TextBrush");
        try
        {
            await output.StopAsync(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Error.Text = Strings.DeviceError; }
        lastOnAir = default;
        RefreshHeadphones();
        bannerModel.SetAudio(output.Mode);
        RefreshSilence();
        ResetRundownPreparation();
        PublishStudioState();
        StartRundownButton.IsEnabled = false;
        Connection.Visibility = Visibility.Visible;
    }

    private void SourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourcePicker.SelectedIndex < 0)
            return;
        ShowFiles();
        Error.Text = "";
        if (timer.IsEnabled)
            Refresh();
    }

    private void ShowFiles()
    {
        int index = SourcePicker.SelectedIndex;
        FileName.Text = files[index] ?? Strings.Empty;
        NextFile.Text = preparedFiles[index] is { } name ? string.Format(Strings.Ready, name) : Strings.NoNext;
    }

    private void ShowDefaults()
    {
        var fades = players.DefaultFades;
        FadeIn.Text = fades.FadeIn.TotalMilliseconds.ToString("F0");
        FadeOut.Text = fades.FadeOut.TotalMilliseconds.ToString("F0");
        Crossfade.Text = fades.Crossfade.TotalMilliseconds.ToString("F0");
        Curve.SelectedIndex = (int)fades.Curve;
        FadeStatus.Text = "";
    }

    private void ResetFadesClick(object sender, RoutedEventArgs e) => ShowDefaults();

    private FadeSettings? ReadFades()
    {
        FadeStatus.Foreground = Themed("ErrorTextBrush");
        if (!int.TryParse(FadeIn.Text, out int attack) || attack < 0 ||
            !int.TryParse(FadeOut.Text, out int release) || release < 0 ||
            !int.TryParse(Crossfade.Text, out int overlap) || overlap < 0)
        {
            FadeStatus.Text = Strings.InvalidFades;
            return null;
        }
        FadeStatus.Text = "";
        return new FadeSettings(TimeSpan.FromMilliseconds(attack), TimeSpan.FromMilliseconds(release),
            TimeSpan.FromMilliseconds(overlap), (FadeCurve)Curve.SelectedIndex);
    }

    private async void SaveFadesClick(object sender, RoutedEventArgs e)
    {
        if (ReadFades() is not { } fades)
            return;
        FadeEditor.IsEnabled = Open.IsEnabled = Preload.IsEnabled = false;
        try
        {
            await fadePreferences.SaveAsync(fades, lifetime.Token);
            FadeStatus.Foreground = Themed("AccentBrush");
            FadeStatus.Text = Strings.FadesSaved;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { FadeStatus.Text = Strings.FadeSaveError; }
        finally
        {
            FadeEditor.IsEnabled = Open.IsEnabled = Preload.IsEnabled = true;
        }
    }

    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Strings.Filter };
        if (dialog.ShowDialog(this) == true)
            await LoadFileAsync(SourcePicker.SelectedIndex, dialog.FileName, new(dialog.SafeFileName), sender == Preload);
    }

    private void TrackDragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanLoad(SourcePicker.SelectedIndex) && SourcePicker.SelectedIndex < (int)PlayerId.Preview &&
            e.Data.GetDataPresent(typeof(MediaRow))
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void TrackDrop(object sender, DragEventArgs e)
    {
        TrackDragOver(sender, e);
        if (e.Effects == DragDropEffects.Copy && e.Data.GetData(typeof(MediaRow)) is MediaRow row)
            await PreloadMediaAsync(SourcePicker.SelectedIndex, row);
    }

    private bool CanLoad(int index) => timer.IsEnabled && loadingIndex < 0 && index >= 0 &&
        (index > 1 || !RundownOwnsDecks) &&
        output.IsAudible((PlayerId)index);

    private Task PreloadMediaAsync(int index, MediaRow row) => LoadFileAsync(index, row.Track.Path,
        new(row.Track.Title, row.Track.Artist, row.Category.Value?.Color) { MediaId = row.Track.Id }, true, row.Track.PlayMarkers,
        row.Track.Loudness, row.Track.IntroLoop);

    private async Task LoadFileAsync(int index, string path, PlaybackDisplay display, bool preload,
        PlaybackMarkers markers = default, MediaLoudness loudness = default, bool introLoop = false)
    {
        if (!CanLoad(index) || ReadFades() is not { } fades)
            return;

        loadingIndex = index;
        FadeEditor.IsEnabled = Open.IsEnabled = Preload.IsEnabled = StartNext.IsEnabled = false;
        Error.Text = "";
        try
        {
            if (display.MediaId is null && mediaRepository is not null &&
                (await mediaRepository.FindPathsAsync([path], lifetime.Token)).FirstOrDefault() is { } known)
                display = display with { MediaId = known.Id };
            var player = players[(PlayerId)index];
            if (preload)
            {
                await player.PreloadAsync(path, lifetime.Token, fades, markers, display, loudness, introLoop);
                preparedFiles[index] = display.Title;
            }
            else
            {
                await player.LoadAsync(path, lifetime.Token, fades, display, loudness);
                files[index] = display.Title;
                preparedFiles[index] = null;
            }
            ShowDefaults();
            if (index == SourcePicker.SelectedIndex)
                ShowFiles();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { Error.Text = Strings.FileError; }
        finally
        {
            loadingIndex = -1;
            FadeEditor.IsEnabled = Open.IsEnabled = Preload.IsEnabled = true;
        }
    }

    private void StartNextClick(object sender, RoutedEventArgs e) => StartPrepared(SourcePicker.SelectedIndex);

    private void StartPrepared(int index)
    {
        if (index <= 1 && RundownOwnsDecks)
            return;
        var player = players[(PlayerId)index];
        if (player.IsPreparedOutsideValidity)
        {
            Error.Text = LibraryText.OutsideValidity;
            return;
        }
        bool accepted = player.TryStartNext();
        Report(accepted);
        if (accepted)
            ShowPreparedStarted(index);
    }

    private void ShowPreparedStarted(int index)
    {
        files[index] = preparedFiles[index];
        preparedFiles[index] = null;
        StartNext.IsEnabled = false;
        if (index <= 1)
            SourcePicker.SelectedIndex = 1 - index;
        ShowFiles();
    }

    private void PlayClick(object sender, RoutedEventArgs e) => PlayCurrent(SourcePicker.SelectedIndex);
    private void PauseClick(object sender, RoutedEventArgs e) => Report(SelectedPlayer.TryPause());
    private void StopClick(object sender, RoutedEventArgs e) => StopSource(SourcePicker.SelectedIndex);
    private void Report(bool accepted) => Error.Text = accepted ? "" : Strings.Busy;

    private void Refresh()
    {
        if (output.Mode == OutputMode.Offline)
        {
            Disconnect(true);
            return;
        }
        bannerModel.SetAudio(output.Mode, output.IsFallback);

        RefreshSilence();
        panic.Tick();
        ApplyFaderEvents();
        RefreshRundownQueue();
        ReleaseAfterAdBreak();
        PublishFaderPlans();
        RefreshRundownActions();
        RefreshRundown();
        ShowFixedTime();
        RefreshMeters();
        for (int i = 0; i < labels.Length; i++)
        {
            bool active = players[(PlayerId)i].Snapshot.State is PlayerState.Playing or PlayerState.Ending;
            var color = active ? Themed("AccentBrush") : Themed("TextBrush");
            if (labels[i].Foreground != color)
                labels[i].Foreground = color;
        }

        var snapshot = SelectedPlayer.Snapshot;
        bool playing = snapshot.State is PlayerState.Playing or PlayerState.Ending;
        Play.IsEnabled = !playing && output.IsAudible((PlayerId)SourcePicker.SelectedIndex) && snapshot.State != PlayerState.Empty &&
            (SourcePicker.SelectedIndex > 1 || !RundownOwnsDecks || snapshot.State == PlayerState.Paused);
        StartNext.IsEnabled = SourcePicker.SelectedIndex != loadingIndex && SelectedPlayer.HasNext &&
            (SourcePicker.SelectedIndex > 1 || !RundownOwnsDecks);
        Open.IsEnabled = Preload.IsEnabled = CanLoad(SourcePicker.SelectedIndex);
        Pause.IsEnabled = playing;
        Stop.IsEnabled = playing || snapshot.State is PlayerState.Paused or PlayerState.Played;
        Time.Text = string.Format(Strings.Progress, snapshot.Position, snapshot.Duration);
        if (snapshot.DecodeFailed)
            Error.Text = Strings.FileError;
    }

    protected override void OnClosed(EventArgs e)
    {
        timer.Stop();
        estimatesTimer.Stop();
        SuspendRundown();
        ClosePortalAir();
        rundownAutosave?.Close(TimeSpan.FromSeconds(3));
        cartridgeTimer.Stop();
        panic.Dispose();
        cartridgeModel?.Close();
        cartWallCore?.Close();
        FlushRegieNotes();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}

public static class Strings
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.Strings", typeof(Strings).Assembly);
    public static string RundownMode => Resources.GetString(nameof(RundownMode))!;
    public static string RundownManual => Resources.GetString(nameof(RundownManual))!;
    public static string RundownAssisted => Resources.GetString(nameof(RundownAssisted))!;
    public static string RundownAuto => Resources.GetString(nameof(RundownAuto))!;
    public static string RundownFade => Resources.GetString(nameof(RundownFade))!;
    public static string RundownCut => Resources.GetString(nameof(RundownCut))!;
    public static string RundownTitle => Resources.GetString(nameof(RundownTitle))!;
    public static string RundownTime => Resources.GetString(nameof(RundownTime))!;
    public static string RundownIntro => Resources.GetString(nameof(RundownIntro))!;
    public static string RundownDuration => Resources.GetString(nameof(RundownDuration))!;
    public static string RundownTransition => Resources.GetString(nameof(RundownTransition))!;
    public static string RundownStart => Resources.GetString(nameof(RundownStart))!;
    public static string RundownPutFirst => Resources.GetString(nameof(RundownPutFirst))!;
    public static string RundownRemove => Resources.GetString(nameof(RundownRemove))!;
    public static string RundownPfl => Resources.GetString(nameof(RundownPfl))!;
    public static string RundownAdd => Resources.GetString(nameof(RundownAdd))!;
    public static string RundownPreparing => Resources.GetString(nameof(RundownPreparing))!;
    public static string RundownPrepareFailed => Resources.GetString(nameof(RundownPrepareFailed))!;
    public static string RundownApproximate => Resources.GetString(nameof(RundownApproximate))!;
    public static string RundownRemaining => Resources.GetString(nameof(RundownRemaining))!;
    public static string RundownFinish => Resources.GetString(nameof(RundownFinish))!;
    public static string RundownAlertSettings => Resources.GetString(nameof(RundownAlertSettings))!;
    public static string RundownOrangeSeconds => Resources.GetString(nameof(RundownOrangeSeconds))!;
    public static string RundownRedSeconds => Resources.GetString(nameof(RundownRedSeconds))!;
    public static string RundownAlertInvalid => Resources.GetString(nameof(RundownAlertInvalid))!;
    public static string RundownAlertLoadError => Resources.GetString(nameof(RundownAlertLoadError))!;
    public static string RundownTitleArtist => Resources.GetString(nameof(RundownTitleArtist))!;
    public static string PlaybackProgress => Resources.GetString(nameof(PlaybackProgress))!;
    public static string NoOnAirTitle => Resources.GetString(nameof(NoOnAirTitle))!;
    public static string OnAirTime => Resources.GetString(nameof(OnAirTime))!;
    public static string IntroCountdown => Resources.GetString(nameof(IntroCountdown))!;
    public static string XUsbPair => Resources.GetString(nameof(XUsbPair))!;
    public static string MixRoute => Resources.GetString(nameof(MixRoute))!;
    public static string Program => Resources.GetString(nameof(Program))!;
    public static string Saturated => Resources.GetString(nameof(Saturated))!;
    public static string SaturatedHelp => Resources.GetString(nameof(SaturatedHelp))!;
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
    public static string MixFallback => Resources.GetString(nameof(MixFallback))!;
    public static string Mix => Resources.GetString(nameof(Mix))!;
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
    public static string Preload => Resources.GetString(nameof(Preload))!;
    public static string StartNext => Resources.GetString(nameof(StartNext))!;
    public static string NoNext => Resources.GetString(nameof(NoNext))!;
    public static string Ready => Resources.GetString(nameof(Ready))!;
    public static string FadeTitle => Resources.GetString(nameof(FadeTitle))!;
    public static string FadeHelp => Resources.GetString(nameof(FadeHelp))!;
    public static string FadeIn => Resources.GetString(nameof(FadeIn))!;
    public static string FadeOut => Resources.GetString(nameof(FadeOut))!;
    public static string Crossfade => Resources.GetString(nameof(Crossfade))!;
    public static string Curve => Resources.GetString(nameof(Curve))!;
    public static string Linear => Resources.GetString(nameof(Linear))!;
    public static string EqualPower => Resources.GetString(nameof(EqualPower))!;
    public static string ResetFades => Resources.GetString(nameof(ResetFades))!;
    public static string SaveFades => Resources.GetString(nameof(SaveFades))!;
    public static string FadesSaved => Resources.GetString(nameof(FadesSaved))!;
    public static string InvalidFades => Resources.GetString(nameof(InvalidFades))!;
    public static string FadeSaveError => Resources.GetString(nameof(FadeSaveError))!;
    public static string FadeLoadError => Resources.GetString(nameof(FadeLoadError))!;
}

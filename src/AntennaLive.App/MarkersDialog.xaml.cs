using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AntennaLive.Audio;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class MarkersDialog : Window
{
    private readonly MediaItem track;
    private readonly TimeSpan duration;
    private readonly AutoCues autoCues;
    private readonly StudioPreview? preview;
    private readonly StudioOutput? output;
    private readonly Dictionary<MarkerKind, TextBox> fields;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private TimeSpan playFrom;
    private bool starting;
    private bool updating;

    public PlaybackMarkers Markers { get; private set; }
    public bool IntroLoopEnabled { get; private set; }

    /// <param name="preview">Pré-écoute du studio ; sans elle, l'éditeur reste utilisable mais muet.</param>
    internal MarkersDialog(MediaItem track, StudioPreview? preview, StudioOutput? output) : this(track)
    {
        this.preview = preview;
        this.output = output;
        PlayButton.IsEnabled = preview is not null && output is not null;
    }

    public MarkersDialog(MediaItem track)
    {
        InitializeComponent();
        this.track = track;
        duration = track.Duration;
        TrackTitle.Text = track.Title;
        FormatHint.Text = string.Format(CultureInfo.CurrentCulture, LibraryText.MarkerFormat, duration);
        fields = new()
        {
            [MarkerKind.CueIn] = CueIn,
            [MarkerKind.IntroEnd] = IntroEnd,
            [MarkerKind.Segue] = Segue,
            [MarkerKind.OutroStart] = OutroStart,
            [MarkerKind.FadeOut] = FadeOut,
            [MarkerKind.CueOut] = CueOut
        };
        var markers = track.Markers;
        CueIn.Text = Format(markers.CueIn);
        IntroEnd.Text = Format(markers.IntroEnd);
        Segue.Text = Format(markers.Segue);
        OutroStart.Text = Format(markers.OutroStart);
        FadeOut.Text = Format(markers.FadeOut);
        CueOut.Text = Format(markers.CueOut);
        autoCues = track.AutoCues;
        IntroLoop.IsChecked = track.IntroLoop;
        AdoptButton.IsEnabled = autoCues.CueIn is not null || autoCues.CueOut is not null;
        Analysis.Text = string.Format(CultureInfo.CurrentCulture, LoudnessText.MarkersAnalysis,
            track.Loudness.Lufs is { } lufs ? string.Format(CultureInfo.CurrentCulture, LoudnessText.LufsValue, lufs) : LoudnessText.NotMeasured,
            autoCues.CueIn is { } cueIn ? Format(cueIn) : LoudnessText.NoCue,
            autoCues.CueOut is { } cueOut ? Format(cueOut) : LoudnessText.NoCue);

        PlayButton.IsEnabled = false;
        Wave.Markers = markers;
        Wave.AutoCues = autoCues;
        Wave.Message = LibraryText.WaveformLoading;
        Wave.SetTrack(null, duration);
        Wave.MarkerChanged += (kind, time) =>
        {
            updating = true;
            fields[kind].Text = Format(time);
            updating = false;
            Validate();
        };
        Wave.CursorChanged += _ => ShowPosition();
        Wave.SelectionChanged += kind =>
        {
            foreach (var (field, box) in fields)
            {
                if (field == kind)
                    box.BorderBrush = (System.Windows.Media.Brush)FindResource("AccentBrush");
                else
                    box.ClearValue(Control.BorderBrushProperty);
            }
        };
        foreach (var (kind, box) in fields)
        {
            box.TextChanged += (_, _) => FieldChanged();
            box.GotKeyboardFocus += (_, _) => Wave.Selected = kind;
        }

        clock.Tick += (_, _) => Tick();
        Loaded += async (_, _) =>
        {
            CueIn.Focus();
            clock.Start();
            await LoadWaveformAsync();
        };
        Closed += async (_, _) =>
        {
            clock.Stop();
            lifetime.Cancel();
            await StopPreviewAsync();
            lifetime.Dispose();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox && PlayButton.IsEnabled)
            {
                e.Handled = true;
                if (Playing)
                    StopClick(this, e);
                else
                    PlayClick(this, e);
            }
        };
        ShowPosition();
    }

    private bool Playing => !starting && preview is not null && output is not null && preview.IsPlayingFor(this) &&
        output.PreviewSnapshot.State is PlayerState.Playing or PlayerState.Ending;

    /// <summary>Millisecondes exactes ; la précision au-delà (anciens repères) n'est montrée que quand elle existe.</summary>
    private static string Format(TimeSpan? value) => value is not { } time ? "" :
        time.Ticks % TimeSpan.TicksPerMillisecond == 0
            ? time.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture)
            : time.ToString("c", CultureInfo.InvariantCulture);

    private static bool TryParse(string text, out TimeSpan? result)
    {
        result = null;
        text = text.Trim();
        if (text.Length == 0)
            return true;
        if (text.Count(c => c == ':') != 2 ||
            !TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out var value))
            return false;

        result = value;
        return true;
    }

    private bool TryReadFields(out PlaybackMarkers markers)
    {
        markers = default;
        if (!TryParse(CueIn.Text, out var cueIn) || !TryParse(IntroEnd.Text, out var introEnd) ||
            !TryParse(Segue.Text, out var segue) || !TryParse(OutroStart.Text, out var outroStart) ||
            !TryParse(FadeOut.Text, out var fadeOut) || !TryParse(CueOut.Text, out var cueOut))
            return false;

        markers = new PlaybackMarkers(cueIn, introEnd, segue, outroStart, fadeOut, cueOut);
        return true;
    }

    private void FieldChanged()
    {
        if (updating)
            return;
        // Un champ à moitié saisi n'est pas une erreur : la forme d'onde garde les derniers repères valides.
        if (TryReadFields(out var markers))
            Wave.Markers = markers;
        Validate();
    }

    private void Validate()
    {
        Error.Text = TryReadFields(out var markers) && markers != default && !markers.Fits(duration)
            ? LibraryText.MarkersOutOfOrder : "";
    }

    private async Task LoadWaveformAsync()
    {
        try
        {
            var peaks = await WaveformReader.ReadAsync(track.Path, lifetime.Token);
            if (!lifetime.IsCancellationRequested)
                Wave.SetTrack(peaks, duration);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!lifetime.IsCancellationRequested)
            {
                Wave.Message = LibraryText.WaveformError;
                Wave.SetTrack(null, duration);
            }
        }
    }

    private void Tick()
    {
        bool playing = Playing;
        TimeSpan? head = playing ? playFrom + output!.PreviewSnapshot.Position : null;
        Wave.Playhead = head;
        if (playing)
            Wave.RevealPlayhead();
        ShowPosition();
    }

    private void ShowPosition()
    {
        string none = LibraryText.NoPosition;
        var view = Wave.Viewport;
        Position.Text = string.Format(CultureInfo.CurrentCulture, LibraryText.CursorAt,
            Wave.EditCursor is { } cursor ? WaveformControl.FormatTime(cursor, true) : none,
            Wave.Playhead is { } head ? WaveformControl.FormatTime(head, true) : none,
            Wave.Peaks is null ? none : WaveformControl.FormatTime(view.Visible > duration ? duration : view.Visible, true));
    }

    private async void PlayClick(object sender, RoutedEventArgs e)
    {
        if (preview is null || output is null)
            return;
        var from = Wave.EditCursor ?? autoCues.Apply(Wave.Markers, duration).CueIn ?? TimeSpan.Zero;
        PreviewStatus.Text = "";
        starting = true;
        playFrom = from;
        try
        {
            PreviewStatus.Text = await preview.PlayFromAsync(this, track, from, lifetime.Token);
        }
        finally
        {
            starting = false;
        }
    }

    private async void StopClick(object sender, RoutedEventArgs e) => await StopPreviewAsync();

    private async Task StopPreviewAsync()
    {
        if (preview is null)
            return;
        try
        {
            string reason = await preview.StopAsync(this);
            if (IsLoaded)
                PreviewStatus.Text = reason;
        }
        catch (Exception) when (!IsLoaded)
        {
            // La fenêtre se ferme : plus rien à afficher.
        }
    }

    private void PlaceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name } || !Enum.TryParse<MarkerKind>(name, out var kind))
            return;
        // Pendant l'écoute, la tête de lecture : on marque en entendant. Sinon, le curseur posé à la souris.
        if ((Playing ? Wave.Playhead : Wave.EditCursor) is not { } time)
        {
            Error.Text = LibraryText.NoPlacePosition;
            return;
        }

        time = TimeSpan.FromMilliseconds(Math.Round(time.TotalMilliseconds));
        updating = true;
        fields[kind].Text = Format(time);
        updating = false;
        FieldChanged();
        Wave.Selected = kind;
        if (!Playing)
            Wave.CenterOn(time);
    }

    private void AdoptClick(object sender, RoutedEventArgs e)
    {
        if (autoCues.CueIn is { } cueIn)
            CueIn.Text = Format(cueIn);
        if (autoCues.CueOut is { } cueOut)
            CueOut.Text = Format(cueOut);
    }

    private void ZoomInClick(object sender, RoutedEventArgs e) => Wave.ZoomIn();

    private void ZoomOutClick(object sender, RoutedEventArgs e) => Wave.ZoomOut();

    private void ZoomFitClick(object sender, RoutedEventArgs e) => Wave.FitAll();

    private void LogScaleClick(object sender, RoutedEventArgs e) => Wave.LogScale = LogScale.IsChecked == true;

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!TryReadFields(out var markers))
        {
            Error.Text = LibraryText.MarkerInvalidTime;
            return;
        }

        if (markers != default && !markers.Fits(duration))
        {
            Error.Text = LibraryText.MarkerInvalidRange;
            return;
        }

        bool introLoop = IntroLoop.IsChecked == true;
        var played = autoCues.Apply(markers, duration);
        if (introLoop && (markers.IntroEnd is not { } intro || intro - (played.CueIn ?? TimeSpan.Zero) < TimeSpan.FromSeconds(1)))
        {
            Error.Text = LoudnessText.MarkersIntroLoopNeedsIntro;
            return;
        }

        IntroLoopEnabled = introLoop;
        Markers = markers;
        DialogResult = true;
    }
}

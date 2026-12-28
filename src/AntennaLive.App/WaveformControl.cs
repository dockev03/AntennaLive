using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using AntennaLive.Core;

namespace AntennaLive.App;

public enum MarkerKind { CueIn, IntroEnd, Segue, OutroStart, FadeOut, CueOut }

/// <summary>
/// Forme d'onde zoomable (MED-08) avec marqueurs, cues proposés, curseur et tête de lecture. Éditable dans l'éditeur de
/// marqueurs (souris, tactile à un ou deux doigts, clavier), en lecture seule sur les lecteurs A/B. Dessinée directement :
/// la géométrie de la forme d'onde n'est reconstruite que si la fenêtre change, pas à chaque mouvement de la tête de lecture.
/// </summary>
public sealed class WaveformControl : FrameworkElement
{
    private const double RulerHeight = 20;
    private const double MouseGrab = 8;
    private const double TouchGrab = 24;
    private const double DragThreshold = 4;
    private const int LabelRows = 3;
    private const double MinGridSpacing = 6;
    private static readonly MarkerKind[] Kinds = Enum.GetValues<MarkerKind>();
    private static readonly double[] RulerSteps =
        [0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800, 3600];

    private readonly Dictionary<int, double> pointers = [];
    private WaveformPeaks? peaks;
    private WaveformViewport viewport = new(TimeSpan.Zero, 1);
    private TimeSpan duration;
    private sbyte[] columnMin = [];
    private sbyte[] columnMax = [];
    private StreamGeometry? geometry;
    private (WaveformPeaks? Peaks, long Start, long PerPixel, int Width, int Height, bool Log) geometryKey;
    private PlaybackMarkers markers;
    private AutoCues autoCues;
    private TimeSpan? cursor;
    private TimeSpan? playhead;
    private BeatGrid? grid;
    private bool gridReliable;
    private bool showGrid = true;
    private bool logScale;
    private string message = "";
    private MarkerKind? selected;
    private MarkerKind? dragKind;
    private bool panning;
    private bool panMoved;
    private double lastX;
    private double startX;
    private double lastPinchDistance;

    public WaveformControl()
    {
        Focusable = true;
        ClipToBounds = true;
        Height = 120;
        SnapsToDevicePixels = true;
        SizeChanged += (_, _) =>
        {
            viewport.Resize(ActualWidth);
            Invalidate();
        };
    }

    /// <summary>Vrai dans l'éditeur : marqueurs déplaçables, curseur, zoom. Faux sur un lecteur A/B : affichage seul.</summary>
    public bool Editable { get; set; }

    public bool ShowRuler { get; set; }

    /// <summary>Bande de lecteur : traits fins, ni poignées ni étiquettes.</summary>
    public bool Compact { get; set; }

    /// <summary>Heure UTC du début : la règle affiche alors l'heure locale, sur des valeurs rondes (ANI-13).</summary>
    public DateTime? RulerOrigin { get; set; }

    /// <summary>Parties sans son, grisées (ANI-13).</summary>
    public IReadOnlyList<(TimeSpan Start, TimeSpan End)> Gaps { get; set; } = [];

    /// <summary>Étiquettes propres à l'appelant, à la place de celles des marqueurs.</summary>
    public Func<MarkerKind, string>? TagFor { get; set; }

    public event Action<MarkerKind, TimeSpan>? MarkerChanged;
    public event Action<TimeSpan>? CursorChanged;
    public event Action<MarkerKind?>? SelectionChanged;

    public WaveformPeaks? Peaks => peaks;
    public WaveformViewport Viewport => viewport;

    public PlaybackMarkers Markers { get => markers; set { markers = value; Invalidate(); } }
    public AutoCues AutoCues { get => autoCues; set { autoCues = value; Invalidate(); } }
    public TimeSpan? EditCursor { get => cursor; set { cursor = value; Invalidate(); } }

    /// <summary>Position de lecture dans le fichier. Faire défiler la fenêtre pour la suivre reste le choix de l'appelant.</summary>
    public TimeSpan? Playhead
    {
        get => playhead;
        set
        {
            if (playhead == value)
                return;
            playhead = value;
            InvalidateVisual();
        }
    }

    public bool LogScale { get => logScale; set { logScale = value; Invalidate(); } }

    /// <summary>Grille de temps (AUD-17) : temps en traits fins, premiers temps de mesure plus marqués.</summary>
    public BeatGrid? Grid { get => grid; set { grid = value; InvalidateVisual(); } }

    /// <summary>Grille non fiable : dessinée en pointillés.</summary>
    public bool GridReliable { get => gridReliable; set { gridReliable = value; InvalidateVisual(); } }

    /// <summary>Grille dessinée et repères aimantés aux temps.</summary>
    public bool ShowGrid { get => showGrid; set { showGrid = value; InvalidateVisual(); } }

    /// <summary>Texte affiché à la place de la forme d'onde : chargement, fichier illisible, pas d'analyse.</summary>
    public string Message { get => message; set { message = value; InvalidateVisual(); } }

    public MarkerKind? Selected
    {
        get => selected;
        set
        {
            if (selected == value)
                return;
            selected = value;
            SelectionChanged?.Invoke(value);
            InvalidateVisual();
        }
    }

    public void SetTrack(WaveformPeaks? newPeaks, TimeSpan trackDuration)
    {
        peaks = newPeaks;
        duration = trackDuration;
        viewport = new WaveformViewport(trackDuration, Math.Max(1, ActualWidth));
        Invalidate();
    }

    public void ZoomIn() => Zoom(ActualWidth / 2, 2);
    public void ZoomOut() => Zoom(ActualWidth / 2, 0.5);

    public void FitAll()
    {
        viewport.Fit();
        Invalidate();
    }

    /// <summary>Centre la fenêtre sur ce temps, au zoom courant.</summary>
    public void CenterOn(TimeSpan time)
    {
        viewport.Pan(viewport.XAt(time) - viewport.Width / 2);
        Invalidate();
    }

    public void RevealPlayhead()
    {
        if (playhead is { } time)
        {
            double before = viewport.Start.Ticks;
            viewport.Reveal(time);
            if (viewport.Start.Ticks != before)
                Invalidate();
        }
    }

    public static string FormatTime(TimeSpan time, bool milliseconds)
    {
        int minutes = (int)time.TotalMinutes;
        return milliseconds
            ? string.Create(CultureInfo.InvariantCulture, $"{minutes}:{time.Seconds:00}.{time.Milliseconds:000}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{time.Seconds:00}");
    }

    private void Invalidate()
    {
        geometry = null;
        InvalidateVisual();
    }

    private void Zoom(double x, double factor)
    {
        viewport.ZoomAt(x, factor);
        Invalidate();
    }

    // ---- Dessin ----

    protected override void OnRender(DrawingContext context)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 2 || height < 2)
            return;

        double top = ShowRuler ? RulerHeight : 0;
        var wave = new Rect(0, top, width, Math.Max(1, height - top));
        context.DrawRectangle(Themed("SurfaceRaisedBrush", Brushes.Black), null, new Rect(0, 0, width, height));

        if (peaks is null || peaks.IsEmpty || duration <= TimeSpan.Zero)
        {
            DrawCentered(context, message, width, height);
            return;
        }

        var axis = new Pen(Themed("LineBrush", Brushes.Gray), 1);
        context.DrawLine(axis, new Point(0, wave.Top + wave.Height / 2), new Point(width, wave.Top + wave.Height / 2));
        DrawWave(context, wave);
        DrawGaps(context, wave);
        DrawOutsideShade(context, wave);
        DrawGrid(context, wave);
        if (ShowRuler)
            DrawRuler(context, width);
        DrawAutoCues(context, wave);
        DrawMarkers(context, wave);
        DrawCursorAndPlayhead(context, wave);
        if (IsKeyboardFocused)
            context.DrawRectangle(null, new Pen(Themed("AccentBrush", Brushes.White), 1), new Rect(0.5, 0.5, width - 1, height - 1));
    }

    private void DrawWave(DrawingContext context, Rect area)
    {
        int columns = (int)Math.Ceiling(area.Width);
        var key = (peaks, viewport.Start.Ticks, viewport.PerPixel.Ticks, columns, (int)area.Height, logScale);
        if (geometry is null || key != geometryKey)
        {
            if (columnMin.Length != columns)
            {
                columnMin = new sbyte[columns];
                columnMax = new sbyte[columns];
            }
            peaks!.Columns(viewport.Start, viewport.PerPixel, columnMin, columnMax);
            geometry = BuildGeometry(area, columns);
            geometryKey = key;
        }
        context.DrawGeometry(Themed("AccentBrush", Brushes.LightGreen), null, geometry);
    }

    private StreamGeometry BuildGeometry(Rect area, int columns)
    {
        double middle = area.Top + area.Height / 2;
        double half = area.Height / 2 - 1;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            // Limite haute puis limite basse en sens inverse : une seule forme pleine, un trait de 1 px au minimum.
            context.BeginFigure(new Point(0, middle - Math.Max(0.5, Scale(columnMax[0]) * half)), true, true);
            for (int x = 1; x < columns; x++)
                context.LineTo(new Point(x, middle - Math.Max(0.5, Scale(columnMax[x]) * half)), true, false);
            for (int x = columns - 1; x >= 0; x--)
                context.LineTo(new Point(x, middle + Math.Max(0.5, -Scale(columnMin[x]) * half)), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Amplitude signée de -1 à 1. En dB, 0 dBFS en haut et -60 dB à l'axe : les intros très faibles se voient.</summary>
    private double Scale(sbyte value)
    {
        double magnitude = Math.Abs(value) / (double)sbyte.MaxValue;
        if (logScale)
            magnitude = magnitude <= 0 ? 0 : Math.Max(0, (20 * Math.Log10(magnitude) + 60) / 60);
        return value < 0 ? -magnitude : magnitude;
    }

    private void DrawGaps(DrawingContext context, Rect area)
    {
        if (Gaps.Count == 0)
            return;
        var brush = new SolidColorBrush(Color.FromArgb(90, 128, 128, 128));
        brush.Freeze();
        foreach (var (start, end) in Gaps)
        {
            double from = Math.Clamp(viewport.XAt(start), 0, area.Width);
            double to = Math.Clamp(viewport.XAt(end), 0, area.Width);
            if (to > from)
                context.DrawRectangle(brush, null, new Rect(from, area.Top, to - from, area.Height));
        }
    }

    private void DrawOutsideShade(DrawingContext context, Rect area)
    {
        var effective = autoCues.Apply(markers, duration);
        var shade = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0));
        shade.Freeze();
        double from = Math.Clamp(viewport.XAt(effective.CueIn ?? TimeSpan.Zero), 0, area.Width);
        double to = Math.Clamp(viewport.XAt(effective.CueOut ?? duration), 0, area.Width);
        if (from > 0)
            context.DrawRectangle(shade, null, new Rect(0, area.Top, from, area.Height));
        if (to < area.Width)
            context.DrawRectangle(shade, null, new Rect(to, area.Top, area.Width - to, area.Height));
    }

    /// <summary>
    /// Temps dessinés s'ils sont à 6 px au moins les uns des autres, sinon les seuls premiers temps de mesure ; numéro
    /// de mesure en bas, assez espacé pour rester lisible. Au plus une ligne pour 6 px : le dessin reste léger.
    /// </summary>
    private void DrawGrid(DrawingContext context, Rect area)
    {
        if (!showGrid || grid is not { } beats)
            return;
        double beatPixels = beats.BeatSeconds / viewport.PerPixel.TotalSeconds;
        double barPixels = beatPixels * BeatGrid.BeatsPerBar;
        if (barPixels < MinGridSpacing)
            return;

        bool everyBeat = beatPixels >= MinGridSpacing;
        long step = everyBeat ? 1 : BeatGrid.BeatsPerBar;
        long first = beats.IndexAt(viewport.TimeAt(0));
        first -= ((first % step) + step) % step;
        long last = beats.IndexAt(viewport.TimeAt(area.Width)) + 1;
        long labelBars = 1;
        while (barPixels * labelBars < 40)
            labelBars *= 2;

        var brush = Themed("TextBrush", Brushes.White);
        var dash = gridReliable ? null : new DashStyle([2, 4], 0);
        var downbeatPen = new Pen(brush, 1) { DashStyle = dash ?? DashStyles.Solid };
        var beatPen = new Pen(brush, 1) { DashStyle = dash ?? DashStyles.Solid };
        downbeatPen.Freeze();
        beatPen.Freeze();
        for (long index = first; index <= last; index += step)
        {
            var time = beats.BeatTime(index);
            if (time < TimeSpan.Zero || time > duration)
                continue;
            double x = Math.Round(viewport.XAt(time)) + 0.5;
            bool downbeat = BeatGrid.IsDownbeat(index);
            context.PushOpacity(downbeat ? 0.55 : 0.22);
            context.DrawLine(downbeat ? downbeatPen : beatPen, new Point(x, area.Top), new Point(x, area.Bottom));
            context.Pop();
            long bar = BeatGrid.BarNumber(index);
            if (downbeat && !Compact && (bar - 1) % labelBars == 0)
                Text(context, bar.ToString(CultureInfo.CurrentCulture), Themed("MutedBrush", Brushes.Gray), x + 2, area.Bottom - 32);
        }
    }

    private void DrawRuler(DrawingContext context, double width)
    {
        context.DrawRectangle(Themed("SurfaceBrush", Brushes.Black), null, new Rect(0, 0, width, RulerHeight));
        double step = RulerSteps.FirstOrDefault(s => s / viewport.PerPixel.TotalSeconds >= 90, RulerSteps[^1]);
        bool milliseconds = step < 1;
        var pen = new Pen(Themed("DimBrush", Brushes.Gray), 1);
        double offset = RulerOrigin is { } origin ? origin.ToLocalTime().TimeOfDay.TotalSeconds % step : 0;
        long first = (long)Math.Floor((viewport.Start.TotalSeconds + offset) / step);
        for (long index = first; ; index++)
        {
            var time = TimeSpan.FromSeconds(index * step - offset);
            double x = viewport.XAt(time);
            if (x > width)
                break;
            if (x < -80 || time < TimeSpan.Zero || time > duration)
                continue;
            context.DrawLine(pen, new Point(Math.Round(x) + 0.5, RulerHeight - 6), new Point(Math.Round(x) + 0.5, RulerHeight));
            string label = RulerOrigin is { } start
                ? (start + time).ToLocalTime().ToString(milliseconds ? "HH:mm:ss.fff" : "HH:mm:ss", CultureInfo.InvariantCulture)
                : FormatTime(time, milliseconds);
            Text(context, label, Themed("MutedBrush", Brushes.Gray), x + 3, 1);
        }
    }

    private void DrawAutoCues(DrawingContext context, Rect area)
    {
        DrawAuto(context, area, autoCues.CueIn, LibraryText.TagCueIn, MarkerBrush(MarkerKind.CueIn));
        DrawAuto(context, area, autoCues.CueOut, LibraryText.TagCueOut, MarkerBrush(MarkerKind.CueOut));
    }

    private void DrawAuto(DrawingContext context, Rect area, TimeSpan? time, string tag, Brush brush)
    {
        if (time is not { } at)
            return;
        double x = viewport.XAt(at);
        if (x < -1 || x > area.Width + 1)
            return;
        var pen = new Pen(brush, 1) { DashStyle = new DashStyle([3, 3], 0) };
        context.DrawLine(pen, new Point(Math.Round(x) + 0.5, area.Top), new Point(Math.Round(x) + 0.5, area.Bottom));
        if (Compact)
            return;
        Text(context, tag + LibraryText.TagAuto, brush, x + 3, area.Bottom - 16);
    }

    private void DrawMarkers(DrawingContext context, Rect area)
    {
        var occupied = new double[LabelRows];
        foreach (var kind in Kinds.OrderBy(k => Get(k) ?? TimeSpan.MaxValue))
        {
            if (Get(kind) is not { } time)
                continue;
            double x = viewport.XAt(time);
            if (x < -1 || x > area.Width + 1)
                continue;

            var brush = MarkerBrush(kind);
            bool isSelected = selected == kind;
            double line = Math.Round(x) + 0.5;
            context.DrawLine(new Pen(brush, isSelected ? 3 : Compact ? 1 : 2), new Point(line, area.Top), new Point(line, area.Bottom));

            if (Compact)
                continue;

            // Poignée triangulaire en haut : c'est elle qu'on saisit, large au doigt.
            double grab = isSelected ? 8 : 6;
            var handle = new StreamGeometry();
            using (var g = handle.Open())
            {
                g.BeginFigure(new Point(line - grab, area.Top), true, true);
                g.LineTo(new Point(line + grab, area.Top), true, false);
                g.LineTo(new Point(line, area.Top + grab + 2), true, false);
            }
            handle.Freeze();
            context.DrawGeometry(brush, null, handle);

            // Étiquette à droite de la poignée, sur la première rangée libre.
            string tag = TagFor?.Invoke(kind) ?? MarkerTag(kind);
            var text = Format(tag, brush);
            int row = Array.FindIndex(occupied, end => end <= line + 10);
            if (row < 0)
                row = LabelRows - 1;
            double y = area.Top + 2 + row * 14;
            context.DrawRectangle(Themed("SurfaceBrush", Brushes.Black), null, new Rect(line + 10, y, text.Width + 6, text.Height));
            context.DrawText(text, new Point(line + 13, y));
            occupied[row] = line + 10 + text.Width + 8;
        }
    }

    private void DrawCursorAndPlayhead(DrawingContext context, Rect area)
    {
        if (cursor is { } at && viewport.XAt(at) is var cx && cx >= 0 && cx <= area.Width)
        {
            var pen = new Pen(Themed("WarningBrush", Brushes.Yellow), 1) { DashStyle = new DashStyle([2, 2], 0) };
            context.DrawLine(pen, new Point(Math.Round(cx) + 0.5, area.Top), new Point(Math.Round(cx) + 0.5, area.Bottom));
        }
        if (playhead is { } time && viewport.XAt(time) is var px && px >= 0 && px <= area.Width)
            context.DrawLine(new Pen(Themed("TextBrush", Brushes.White), 2), new Point(Math.Round(px) + 0.5, area.Top),
                new Point(Math.Round(px) + 0.5, area.Bottom));
    }

    private void DrawCentered(DrawingContext context, string text, double width, double height)
    {
        if (text.Length == 0)
            return;
        var formatted = Format(text, Themed("MutedBrush", Brushes.Gray));
        context.DrawText(formatted, new Point((width - formatted.Width) / 2, (height - formatted.Height) / 2));
    }

    private void Text(DrawingContext context, string text, Brush brush, double x, double y) =>
        context.DrawText(Format(text, brush), new Point(x, y));

    private FormattedText Format(string text, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private Brush Themed(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private Brush MarkerBrush(MarkerKind kind) => kind switch
    {
        MarkerKind.CueIn => Themed("OkBrush", Brushes.LightGreen),
        MarkerKind.IntroEnd => Themed("WarningBrush", Brushes.Yellow),
        MarkerKind.Segue => Themed("OrangeBrush", Brushes.Orange),
        MarkerKind.OutroStart => Themed("MutedBrush", Brushes.LightGray),
        MarkerKind.FadeOut => Themed("AccentDimBrush", Brushes.Teal),
        _ => Themed("ErrorBrush", Brushes.Red)
    };

    internal static string MarkerTag(MarkerKind kind) => kind switch
    {
        MarkerKind.CueIn => LibraryText.TagCueIn,
        MarkerKind.IntroEnd => LibraryText.TagIntroEnd,
        MarkerKind.Segue => LibraryText.TagSegue,
        MarkerKind.OutroStart => LibraryText.TagOutroStart,
        MarkerKind.FadeOut => LibraryText.TagFadeOut,
        _ => LibraryText.TagCueOut
    };

    private TimeSpan? Get(MarkerKind kind) => kind switch
    {
        MarkerKind.CueIn => markers.CueIn,
        MarkerKind.IntroEnd => markers.IntroEnd,
        MarkerKind.Segue => markers.Segue,
        MarkerKind.OutroStart => markers.OutroStart,
        MarkerKind.FadeOut => markers.FadeOut,
        _ => markers.CueOut
    };

    private void Set(MarkerKind kind, TimeSpan time)
    {
        markers = kind switch
        {
            MarkerKind.CueIn => markers with { CueIn = time },
            MarkerKind.IntroEnd => markers with { IntroEnd = time },
            MarkerKind.Segue => markers with { Segue = time },
            MarkerKind.OutroStart => markers with { OutroStart = time },
            MarkerKind.FadeOut => markers with { FadeOut = time },
            _ => markers with { CueOut = time }
        };
        MarkerChanged?.Invoke(kind, time);
        InvalidateVisual();
    }

    // ---- Entrées : souris, tactile et clavier passent par les mêmes trois gestes ----

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (!Editable || e.ChangedButton != MouseButton.Left || e.StylusDevice is not null)
            return;
        Focus();
        CaptureMouse();
        Begin(-1, e.GetPosition(this).X, MouseGrab);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (pointers.ContainsKey(-1))
            Move(-1, e.GetPosition(this).X);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || !pointers.ContainsKey(-1))
            return;
        ReleaseMouseCapture();
        End(-1);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (pointers.Remove(-1))
            ResetGesture();
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        if (!Editable)
            return;
        Focus();
        e.TouchDevice.Capture(this);
        Begin(e.TouchDevice.Id, e.GetTouchPoint(this).Position.X, TouchGrab);
        e.Handled = true;
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        if (pointers.ContainsKey(e.TouchDevice.Id))
        {
            Move(e.TouchDevice.Id, e.GetTouchPoint(this).Position.X);
            e.Handled = true;
        }
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        if (!pointers.ContainsKey(e.TouchDevice.Id))
            return;
        End(e.TouchDevice.Id);
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        if (pointers.Remove(e.TouchDevice.Id))
            ResetGesture();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!Editable || peaks is null)
            return;
        double x = e.GetPosition(this).X;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            viewport.Pan(-Math.Sign(e.Delta) * viewport.Width * 0.1);
            Invalidate();
        }
        else
            Zoom(x, e.Delta > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!Editable || peaks is null)
            return;
        switch (e.Key)
        {
            case Key.Left or Key.Right when selected is { } kind && Get(kind) is { } time:
                // Un pas de 10 ms ; Maj : 1 ms ; Ctrl : 100 ms. Les flèches ne dépendent pas du zoom.
                double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1
                    : (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 100 : 10;
                var moved = time + TimeSpan.FromMilliseconds(e.Key == Key.Left ? -step : step);
                Set(kind, ClampTime(moved));
                viewport.Reveal(Get(kind)!.Value);
                Invalidate();
                break;
            case Key.Add or Key.OemPlus:
                ZoomIn();
                break;
            case Key.Subtract or Key.OemMinus:
                ZoomOut();
                break;
            case Key.Escape when selected is not null:
                Selected = null;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

    private void Begin(int id, double x, double grab)
    {
        if (peaks is null)
            return;
        pointers[id] = x;
        if (pointers.Count >= 2)
        {
            // Deux doigts : pincement. Le geste en cours (déplacement d'un marqueur ou défilement) est abandonné.
            dragKind = null;
            panning = false;
            lastPinchDistance = Spread();
            return;
        }

        startX = lastX = x;
        panMoved = false;
        if (Hit(x, grab) is { } kind)
        {
            dragKind = kind;
            Selected = kind;
        }
        else
            panning = true;
    }

    private void Move(int id, double x)
    {
        pointers[id] = x;
        if (pointers.Count >= 2)
        {
            double spread = Spread();
            if (lastPinchDistance > 0 && spread > 0)
                Zoom(pointers.Values.Average(), spread / lastPinchDistance);
            lastPinchDistance = spread;
            return;
        }

        if (dragKind is { } kind)
        {
            var candidates = Kinds.Where(k => k != kind).Select(Get).Where(t => t is not null).Select(t => t!.Value)
                .Concat(new[] { autoCues.CueIn, autoCues.CueOut }.Where(t => t is not null).Select(t => t!.Value));
            var raw = viewport.TimeAt(x);
            // Grille affichée (AUD-17) : le repère s'aimante aussi au temps le plus proche.
            if (showGrid && grid is { } beats)
                candidates = candidates.Append(beats.Nearest(raw));
            var time = viewport.Snap(raw, candidates, 6);
            // Posé librement, le repère tombe sur la milliseconde ; aimanté, il prend la valeur exacte de son voisin.
            Set(kind, ClampTime(time == raw ? RoundToMillisecond(raw) : time));
        }
        else if (panning)
        {
            if (Math.Abs(x - startX) > DragThreshold)
                panMoved = true;
            if (panMoved)
            {
                viewport.Pan(lastX - x);
                Invalidate();
            }
            lastX = x;
        }
    }

    private void End(int id)
    {
        bool single = pointers.Count == 1;
        double x = pointers.GetValueOrDefault(id);
        pointers.Remove(id);
        if (single && panning && !panMoved)
        {
            // Un simple appui sur la forme d'onde pose le curseur de pré-écoute.
            var time = RoundToMillisecond(viewport.TimeAt(x));
            cursor = time;
            CursorChanged?.Invoke(time);
            InvalidateVisual();
        }
        ResetGesture();
    }

    private void ResetGesture()
    {
        dragKind = null;
        panning = false;
        if (pointers.Count == 1)
        {
            // Un doigt levé après un pincement : le doigt restant ne doit pas faire sauter la vue.
            panning = true;
            panMoved = true;
            lastX = pointers.Values.First();
        }
    }

    private double Spread() => pointers.Count < 2 ? 0 : Math.Abs(pointers.Values.Max() - pointers.Values.Min());

    private static TimeSpan RoundToMillisecond(TimeSpan time) =>
        TimeSpan.FromTicks((long)Math.Round(time.Ticks / (double)TimeSpan.TicksPerMillisecond) * TimeSpan.TicksPerMillisecond);

    private TimeSpan ClampTime(TimeSpan time) =>
        TimeSpan.FromTicks(Math.Clamp(time.Ticks, 0, Math.Max(0, duration.Ticks)));

    private MarkerKind? Hit(double x, double grab)
    {
        MarkerKind? best = null;
        double distance = grab;
        foreach (var kind in Kinds)
        {
            if (Get(kind) is not { } time)
                continue;
            double gap = Math.Abs(viewport.XAt(time) - x);
            // À égalité, le marqueur sélectionné reste saisi : on peut démêler deux marqueurs superposés.
            if (gap < distance || (gap <= distance && best is not null && selected != best && selected == kind))
            {
                best = kind;
                distance = gap;
            }
        }
        return best;
    }
}

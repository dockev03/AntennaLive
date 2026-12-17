using System.Windows;
using System.Windows.Media;

namespace AntennaLive.App;

/// <summary>
/// Vumètre stéréo (AUD-08) : deux barres fines, gauche au-dessus de droite. Dessiné directement, car redessiné 30 fois par
/// seconde sur une douzaine de lecteurs. Les couleurs viennent du thème unique (PER-04).
/// </summary>
public sealed class LevelMeterView : FrameworkElement
{
    /// <summary>Orange à partir de -9 dB, rouge dans le dernier décibel avant la pleine échelle.</summary>
    private static readonly double OrangeFrom = MeterBallistics.Scale(-9);
    private static readonly double RedFrom = MeterBallistics.Scale(-1);

    public static readonly DependencyProperty ReadingProperty = DependencyProperty.Register(nameof(Reading), typeof(MeterReading),
        typeof(LevelMeterView), new FrameworkPropertyMetadata(default(MeterReading), FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TrackBrushProperty = Themed(nameof(TrackBrush));
    public static readonly DependencyProperty NormalBrushProperty = Themed(nameof(NormalBrush));
    public static readonly DependencyProperty HighBrushProperty = Themed(nameof(HighBrush));
    public static readonly DependencyProperty PeakBrushProperty = Themed(nameof(PeakBrush));

    public LevelMeterView()
    {
        SetResourceReference(TrackBrushProperty, "ControlBrush");
        SetResourceReference(NormalBrushProperty, "OkBrush");
        SetResourceReference(HighBrushProperty, "OrangeBrush");
        SetResourceReference(PeakBrushProperty, "ErrorBrush");
        IsHitTestVisible = false;
        Height = 9;
    }

    public MeterReading Reading { get => (MeterReading)GetValue(ReadingProperty); set => SetValue(ReadingProperty, value); }
    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush? NormalBrush { get => (Brush?)GetValue(NormalBrushProperty); set => SetValue(NormalBrushProperty, value); }
    public Brush? HighBrush { get => (Brush?)GetValue(HighBrushProperty); set => SetValue(HighBrushProperty, value); }
    public Brush? PeakBrush { get => (Brush?)GetValue(PeakBrushProperty); set => SetValue(PeakBrushProperty, value); }

    protected override void OnRender(DrawingContext context)
    {
        double bar = Math.Max(0, (ActualHeight - 1) / 2);
        Draw(context, Reading.Left, 0, bar);
        Draw(context, Reading.Right, bar + 1, bar);
    }

    private void Draw(DrawingContext context, double level, double top, double height)
    {
        context.DrawRectangle(TrackBrush, null, new Rect(0, top, ActualWidth, height));
        Segment(NormalBrush, 0, OrangeFrom);
        Segment(HighBrush, OrangeFrom, RedFrom);
        Segment(PeakBrush, RedFrom, 1);

        void Segment(Brush? brush, double from, double to)
        {
            double end = Math.Min(level, to);
            if (end > from)
                context.DrawRectangle(brush, null, new Rect(from * ActualWidth, top, (end - from) * ActualWidth, height));
        }
    }

    private static DependencyProperty Themed(string name) => DependencyProperty.Register(name, typeof(Brush),
        typeof(LevelMeterView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}

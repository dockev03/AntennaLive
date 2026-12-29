using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AntennaLive.App;

public enum CornerPart { Both, Cover, Bpm }

/// <summary>
/// Pochette et BPM d'un titre, à poser dans un coin (MED-21, MED-20) : lecteurs A/B, cartoucheur, cart wall. Se met à
/// jour quand <see cref="MediaId"/> change ; sans pochette ni tempo, il disparaît et ne prend aucune place.
/// </summary>
public sealed class MediaCornerView : StackPanel
{
    public static readonly DependencyProperty MediaIdProperty = DependencyProperty.Register(
        nameof(MediaId), typeof(long?), typeof(MediaCornerView),
        new PropertyMetadata(null, (d, e) => ((MediaCornerView)d).Reload((long?)e.NewValue)));

    public static readonly DependencyProperty CoverSizeProperty = DependencyProperty.Register(
        nameof(CoverSize), typeof(double), typeof(MediaCornerView), new PropertyMetadata(64d, (d, _) => ((MediaCornerView)d).Resize()));

    public static readonly DependencyProperty PartProperty = DependencyProperty.Register(
        nameof(Part), typeof(CornerPart), typeof(MediaCornerView), new PropertyMetadata(CornerPart.Both, (d, _) => ((MediaCornerView)d).Refresh()));

    public static readonly DependencyProperty TempoBrushKeyProperty = DependencyProperty.Register(
        nameof(TempoBrushKey), typeof(string), typeof(MediaCornerView),
        new PropertyMetadata("MutedBrush", (d, e) => ((MediaCornerView)d).tempo.SetResourceReference(TextBlock.ForegroundProperty, e.NewValue)));

    private readonly Image cover = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Border coverFrame = new()
    {
        CornerRadius = new CornerRadius(4),
        ClipToBounds = true,
        Visibility = Visibility.Collapsed,
        HorizontalAlignment = HorizontalAlignment.Right
    };
    private readonly TextBlock tempo = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right,
        FontWeight = FontWeights.SemiBold,
        Visibility = Visibility.Collapsed
    };
    private long version;

    public MediaCornerView()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        coverFrame.Child = cover;
        Children.Add(tempo);
        Children.Add(coverFrame);
        tempo.SetResourceReference(TextBlock.ForegroundProperty, TempoBrushKey);
        tempo.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeSmall");
        Resize();
    }

    public long? MediaId
    {
        get => (long?)GetValue(MediaIdProperty);
        set => SetValue(MediaIdProperty, value);
    }

    public double CoverSize
    {
        get => (double)GetValue(CoverSizeProperty);
        set => SetValue(CoverSizeProperty, value);
    }

    /// <summary>La pochette seule, le BPM seul, ou les deux (BPM en haut, pochette dessous).</summary>
    public CornerPart Part
    {
        get => (CornerPart)GetValue(PartProperty);
        set => SetValue(PartProperty, value);
    }

    /// <summary>Pinceau du BPM : celui du texte quand le fond est un aplat (case en lecture, cartouche à l'antenne).</summary>
    public string TempoBrushKey
    {
        get => (string)GetValue(TempoBrushKeyProperty);
        set => SetValue(TempoBrushKeyProperty, value);
    }

    private MediaDecor current = MediaDecor.None;

    private void Resize() => coverFrame.Width = coverFrame.Height = CoverSize;

    private async void Reload(long? id)
    {
        long mine = ++version;
        Show(MediaDecor.None);
        if (id is not { } mediaId || MediaDecorations.Shared is not { } decorations)
            return;

        var decor = await decorations.GetAsync(mediaId);
        if (mine == version)
            Show(decor);
    }

    private void Show(MediaDecor decor)
    {
        current = decor;
        Refresh();
    }

    private void Refresh()
    {
        bool showCover = current.Cover is not null && Part != CornerPart.Bpm;
        bool showTempo = current.Bpm.Length > 0 && Part != CornerPart.Cover;
        cover.Source = current.Cover;
        coverFrame.Visibility = showCover ? Visibility.Visible : Visibility.Collapsed;
        tempo.Text = showTempo ? string.Format(LibraryText.BpmCorner, current.Bpm) : "";
        tempo.Visibility = showTempo ? Visibility.Visible : Visibility.Collapsed;
        tempo.Margin = new Thickness(0, 0, 0, showCover ? 3 : 0);
        Visibility = showCover || showTempo ? Visibility.Visible : Visibility.Collapsed;
    }
}

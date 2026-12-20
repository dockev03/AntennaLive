using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AntennaLive.App;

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
        nameof(CoverSize), typeof(double), typeof(MediaCornerView), new PropertyMetadata(44d, (d, _) => ((MediaCornerView)d).Resize()));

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
        Children.Add(coverFrame);
        Children.Add(tempo);
        tempo.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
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
        cover.Source = decor.Cover;
        coverFrame.Visibility = decor.Cover is null ? Visibility.Collapsed : Visibility.Visible;
        tempo.Text = decor.Bpm.Length == 0 ? "" : string.Format(LibraryText.BpmCorner, decor.Bpm);
        tempo.Visibility = decor.Bpm.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Visibility = decor.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
    }
}

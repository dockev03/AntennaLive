using System.Globalization;
using System.Windows;
using AntennaLive.Core;

namespace AntennaLive.App;

public partial class MarkersDialog : Window
{
    private readonly TimeSpan duration;

    public PlaybackMarkers Markers { get; private set; }

    public MarkersDialog(MediaItem track)
    {
        InitializeComponent();
        duration = track.Duration;
        TrackTitle.Text = track.Title;
        FormatHint.Text = string.Format(CultureInfo.CurrentCulture, LibraryText.MarkerFormat, duration);
        var markers = track.Markers;
        CueIn.Text = Format(markers.CueIn);
        IntroEnd.Text = Format(markers.IntroEnd);
        Segue.Text = Format(markers.Segue);
        OutroStart.Text = Format(markers.OutroStart);
        FadeOut.Text = Format(markers.FadeOut);
        CueOut.Text = Format(markers.CueOut);
        Loaded += (_, _) => CueIn.Focus();
    }

    private static string Format(TimeSpan? value) => value?.ToString("c", CultureInfo.InvariantCulture) ?? "";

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

    private void SaveClick(object sender, RoutedEventArgs e)
    {
        if (!TryParse(CueIn.Text, out var cueIn) || !TryParse(IntroEnd.Text, out var introEnd) ||
            !TryParse(Segue.Text, out var segue) || !TryParse(OutroStart.Text, out var outroStart) ||
            !TryParse(FadeOut.Text, out var fadeOut) || !TryParse(CueOut.Text, out var cueOut))
        {
            Error.Text = LibraryText.MarkerInvalidTime;
            return;
        }

        var markers = new PlaybackMarkers(cueIn, introEnd, segue, outroStart, fadeOut, cueOut);
        if (markers != default && !markers.Fits(duration))
        {
            Error.Text = LibraryText.MarkerInvalidRange;
            return;
        }

        Markers = markers;
        DialogResult = true;
    }
}

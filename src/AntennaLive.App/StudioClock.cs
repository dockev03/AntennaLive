using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>Horloge studio (ANI-01) : heure locale <c>HH:MM:SS</c>. Les vues appellent <see cref="Refresh"/> sur le thread UI.</summary>
public sealed class StudioClock(TimeProvider clock) : ObservableObject
{
    private string shown = Format(clock);

    public string Text => shown;

    public static string Format(TimeProvider clock) =>
        TimeZoneInfo.ConvertTime(clock.GetUtcNow(), clock.LocalTimeZone).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Ne notifie que si la seconde affichée a changé.</summary>
    public void Refresh()
    {
        string text = Format(clock);
        if (text == shown)
            return;
        shown = text;
        OnPropertyChanged(nameof(Text));
    }
}

using AntennaLive.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AntennaLive.App;

/// <summary>
/// Compteur jusqu'à la prochaine heure fixe (CON-15), commun aux trois écrans. Compteur orange à 1 min et rouge à 10 s, écart
/// orange à 30 s et rouge à 2 min : les seuils par défaut d'OnAir-Desk.
/// </summary>
public sealed class FixedTimeView : ObservableObject
{
    public bool IsVisible { get; private set => SetProperty(ref field, value); }
    /// <summary>Mode, heure et titre de l'élément.</summary>
    public string Label { get; private set => SetProperty(ref field, value); } = "";
    public string Countdown { get; private set => SetProperty(ref field, value); } = "";
    public RundownAlertLevel CountdownLevel { get; private set => SetProperty(ref field, value); }
    public string Drift { get; private set => SetProperty(ref field, value); } = "";
    public RundownAlertLevel DriftLevel { get; private set => SetProperty(ref field, value); }

    public void Clear() => IsVisible = false;

    /// <param name="left">Négatif quand l'heure est passée et que l'élément attend son tour.</param>
    /// <param name="drift">Écart prévu ; nul tant que le conducteur n'a pas commencé.</param>
    /// <param name="unreadable">Le fichier ne peut pas être lu : l'élément ne partira pas.</param>
    public void Show(string title, FixedTime wanted, TimeSpan left, TimeSpan? drift, bool unreadable)
    {
        Label = string.Format(wanted.Mode == FixedTimeMode.Hard ? BannerText.FixedHard : BannerText.FixedSoft,
            RundownRow.FormatFixed(wanted.Time), title);
        bool late = left <= TimeSpan.Zero;
        Countdown = late ? string.Format(BannerText.FixedLate, RundownRow.FormatDuration(-left))
            : RundownRow.FormatDuration(TimeSpan.FromSeconds(Math.Ceiling(left.TotalSeconds)));
        CountdownLevel = left <= TimeSpan.FromSeconds(10) ? RundownAlertLevel.Red
            : left <= TimeSpan.FromMinutes(1) ? RundownAlertLevel.Orange : RundownAlertLevel.None;
        if (unreadable)
            (Drift, DriftLevel) = (BannerText.FixedUnreadable, RundownAlertLevel.Red);
        else if (late)
            (Drift, DriftLevel) = (BannerText.FixedWaiting, RundownAlertLevel.Red);
        else if (drift is { } gap)
            (Drift, DriftLevel) = Describe(gap);
        else
            (Drift, DriftLevel) = ("", RundownAlertLevel.None);
        IsVisible = true;
    }

    private static (string, RundownAlertLevel) Describe(TimeSpan gap)
    {
        var size = gap.Duration();
        string text = size < TimeSpan.FromSeconds(1) ? BannerText.FixedOnTime
            : string.Format(gap > TimeSpan.Zero ? BannerText.FixedOver : BannerText.FixedShort, RundownRow.FormatDuration(size));
        return (text, DriftAlert(gap));
    }

    internal static RundownAlertLevel DriftAlert(TimeSpan gap)
    {
        var size = gap.Duration();
        return size >= TimeSpan.FromMinutes(2) ? RundownAlertLevel.Red
            : size >= TimeSpan.FromSeconds(30) ? RundownAlertLevel.Orange : RundownAlertLevel.None;
    }
}

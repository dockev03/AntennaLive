using System.Resources;

namespace AntennaLive.App;

public static class CartridgeText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.CartridgeText", typeof(CartridgeText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Cartridges => Resources.GetString(nameof(Cartridges))!;
    public static string Header => Resources.GetString(nameof(Header))!;
    public static string Output => Resources.GetString(nameof(Output))!;
    public static string OutputMix => Resources.GetString(nameof(OutputMix))!;
    public static string Number => Resources.GetString(nameof(Number))!;
    public static string Empty => Resources.GetString(nameof(Empty))!;
    public static string Ready => Resources.GetString(nameof(Ready))!;
    public static string OnAir => Resources.GetString(nameof(OnAir))!;
    public static string Paused => Resources.GetString(nameof(Paused))!;
    public static string Unavailable => Resources.GetString(nameof(Unavailable))!;
    public static string EmptyHint => Resources.GetString(nameof(EmptyHint))!;
    public static string Play => Resources.GetString(nameof(Play))!;
    public static string Pause => Resources.GetString(nameof(Pause))!;
    public static string Eject => Resources.GetString(nameof(Eject))!;
    public static string Load => Resources.GetString(nameof(Load))!;
    public static string Offline => Resources.GetString(nameof(Offline))!;
    public static string Assigned => Resources.GetString(nameof(Assigned))!;
    public static string Ejected => Resources.GetString(nameof(Ejected))!;
    public static string Locked => Resources.GetString(nameof(Locked))!;
    public static string PlayingNoEject => Resources.GetString(nameof(PlayingNoEject))!;
    public static string FileError => Resources.GetString(nameof(FileError))!;
    public static string Busy => Resources.GetString(nameof(Busy))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string LoadError => Resources.GetString(nameof(LoadError))!;
    public static string Settings => Resources.GetString(nameof(Settings))!;
    public static string Count => Resources.GetString(nameof(Count))!;
    public static string ApplyCount => Resources.GetString(nameof(ApplyCount))!;
    public static string InvalidCount => Resources.GetString(nameof(InvalidCount))!;
    public static string CountBlocked => Resources.GetString(nameof(CountBlocked))!;
    public static string PickerTitle => Resources.GetString(nameof(PickerTitle))!;
    public static string Search => Resources.GetString(nameof(Search))!;
    public static string NoResult => Resources.GetString(nameof(NoResult))!;
    public static string MoreResults => Resources.GetString(nameof(MoreResults))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Choose => Resources.GetString(nameof(Choose))!;
    public static string ApplyAlerts => Resources.GetString(nameof(ApplyAlerts))!;
    public static string AlertBlink => Resources.GetString(nameof(AlertBlink))!;
    public static string AlertRed => Resources.GetString(nameof(AlertRed))!;
    public static string AlertOrange => Resources.GetString(nameof(AlertOrange))!;
    public static string InvalidAlerts => Resources.GetString(nameof(InvalidAlerts))!;
    public static string AlertsSaved => Resources.GetString(nameof(AlertsSaved))!;
    public static string AlertsLoadError => Resources.GetString(nameof(AlertsLoadError))!;
    public static string RescueName => Resources.GetString(nameof(RescueName))!;
    public static string EndsIn => Resources.GetString(nameof(EndsIn))!;
}

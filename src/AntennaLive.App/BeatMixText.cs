using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes de l'enchaînement calé sur le temps (AUD-18).</summary>
public static class BeatMixText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.BeatMixText", typeof(BeatMixText).Assembly);

    public static string Title => Resources.GetString(nameof(Title))!;
    public static string Enable => Resources.GetString(nameof(Enable))!;
    public static string Help => Resources.GetString(nameof(Help))!;
    public static string Tolerance => Resources.GetString(nameof(Tolerance))!;
    public static string ReturnRate => Resources.GetString(nameof(ReturnRate))!;
    public static string Invalid => Resources.GetString(nameof(Invalid))!;
    public static string InvalidStored => Resources.GetString(nameof(InvalidStored))!;
    public static string BassSwap => Resources.GetString(nameof(BassSwap))!;
    public static string BassCutoff => Resources.GetString(nameof(BassCutoff))!;
    public static string BassSwapBeats => Resources.GetString(nameof(BassSwapBeats))!;
}

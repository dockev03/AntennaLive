using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes du varispeed des lecteurs A/B (AUD-16).</summary>
public static class SpeedText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.SpeedText", typeof(SpeedText).Assembly);

    public static string Label => Resources.GetString(nameof(Label))!;
    public static string SliderTip => Resources.GetString(nameof(SliderTip))!;
    public static string Reset => Resources.GetString(nameof(Reset))!;
    public static string ResetTip => Resources.GetString(nameof(ResetTip))!;
    public static string Value => Resources.GetString(nameof(Value))!;
    public static string MasterTempo => Resources.GetString(nameof(MasterTempo))!;
    public static string MasterTempoTip => Resources.GetString(nameof(MasterTempoTip))!;
}

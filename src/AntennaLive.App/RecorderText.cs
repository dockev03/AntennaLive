using System.Resources;

namespace AntennaLive.App;

public static class RecorderText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.RecorderText", typeof(RecorderText).Assembly);

    public static string Start => Resources.GetString(nameof(Start))!;
    public static string Stop => Resources.GetString(nameof(Stop))!;
    public static string Input => Resources.GetString(nameof(Input))!;
    public static string DefaultInput => Resources.GetString(nameof(DefaultInput))!;
    public static string Level => Resources.GetString(nameof(Level))!;
    public static string FileName => Resources.GetString(nameof(FileName))!;
    public static string Category => Resources.GetString(nameof(Category))!;
    public static string Saving => Resources.GetString(nameof(Saving))!;
    public static string Loaded => Resources.GetString(nameof(Loaded))!;
    public static string NoFreeCartridge => Resources.GetString(nameof(NoFreeCartridge))!;
    public static string Nothing => Resources.GetString(nameof(Nothing))!;
    public static string StartError => Resources.GetString(nameof(StartError))!;
    public static string SaveError => Resources.GetString(nameof(SaveError))!;
    public static string InputLost => Resources.GetString(nameof(InputLost))!;
    public static string WriteFailed => Resources.GetString(nameof(WriteFailed))!;
    public static string LimitReached => Resources.GetString(nameof(LimitReached))!;
    public static string Gaps => Resources.GetString(nameof(Gaps))!;
}

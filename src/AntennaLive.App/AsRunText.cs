using System.Resources;

namespace AntennaLive.App;

public static class AsRunText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.AsRunText", typeof(AsRunText).Assembly);

    public static string Journal => Resources.GetString(nameof(Journal))!;
    public static string From => Resources.GetString(nameof(From))!;
    public static string Through => Resources.GetString(nameof(Through))!;
    public static string Refresh => Resources.GetString(nameof(Refresh))!;
    public static string Export => Resources.GetString(nameof(Export))!;
    public static string Start => Resources.GetString(nameof(Start))!;
    public static string Source => Resources.GetString(nameof(Source))!;
    public static string Track => Resources.GetString(nameof(Track))!;
    public static string Artist => Resources.GetString(nameof(Artist))!;
    public static string InvalidDates => Resources.GetString(nameof(InvalidDates))!;
    public static string Total => Resources.GetString(nameof(Total))!;
    public static string ReadError => Resources.GetString(nameof(ReadError))!;
    public static string CsvFilter => Resources.GetString(nameof(CsvFilter))!;
    public static string Exported => Resources.GetString(nameof(Exported))!;
    public static string ExportError => Resources.GetString(nameof(ExportError))!;
    public static string WriteError => Resources.GetString(nameof(WriteError))!;
    public static string Dropped => Resources.GetString(nameof(Dropped))!;
    public static string History => Resources.GetString(nameof(History))!;
    public static string Never => Resources.GetString(nameof(Never))!;
}

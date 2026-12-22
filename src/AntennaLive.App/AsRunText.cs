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
    public static string Statistics => Resources.GetString(nameof(Statistics))!;
    public static string Category => Resources.GetString(nameof(Category))!;
    public static string Show => Resources.GetString(nameof(Show))!;
    public static string AllPlays => Resources.GetString(nameof(AllPlays))!;
    public static string FrenchShare => Resources.GetString(nameof(FrenchShare))!;
    public static string NoPlay => Resources.GetString(nameof(NoPlay))!;
    public static string TopTitles => Resources.GetString(nameof(TopTitles))!;
    public static string TopArtists => Resources.GetString(nameof(TopArtists))!;
    public static string Rank => Resources.GetString(nameof(Rank))!;
    public static string Plays => Resources.GetString(nameof(Plays))!;
}

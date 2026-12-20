using System.Resources;

namespace AntennaLive.App;

/// <summary>Textes de l'import / export CSV (MED-24) et de l'import de playlists (MED-28).</summary>
public static class TransferText
{
    private static readonly ResourceManager Resources = new("AntennaLive.App.TransferText", typeof(TransferText).Assembly);

    public static string ExportCsv => Resources.GetString(nameof(ExportCsv))!;
    public static string ImportCsv => Resources.GetString(nameof(ImportCsv))!;
    public static string ListToLibrary => Resources.GetString(nameof(ListToLibrary))!;
    public static string ListToRundown => Resources.GetString(nameof(ListToRundown))!;
    public static string CsvFilter => Resources.GetString(nameof(CsvFilter))!;
    public static string PlaylistFilter => Resources.GetString(nameof(PlaylistFilter))!;
    public static string Close => Resources.GetString(nameof(Close))!;
    public static string Apply => Resources.GetString(nameof(Apply))!;
    public static string Cancel => Resources.GetString(nameof(Cancel))!;
    public static string Row => Resources.GetString(nameof(Row))!;
    public static string Severity => Resources.GetString(nameof(Severity))!;
    public static string Reason => Resources.GetString(nameof(Reason))!;
    public static string Warning => Resources.GetString(nameof(Warning))!;
    public static string Ignored => Resources.GetString(nameof(Ignored))!;
    public static string CsvExportTitle => Resources.GetString(nameof(CsvExportTitle))!;
    public static string CsvExported => Resources.GetString(nameof(CsvExported))!;
    public static string CsvExportFailed => Resources.GetString(nameof(CsvExportFailed))!;
    public static string CsvUnreadable => Resources.GetString(nameof(CsvUnreadable))!;
    public static string CsvReportTitle => Resources.GetString(nameof(CsvReportTitle))!;
    public static string CsvSummary => Resources.GetString(nameof(CsvSummary))!;
    public static string CsvNothing => Resources.GetString(nameof(CsvNothing))!;
    public static string CsvApplied => Resources.GetString(nameof(CsvApplied))!;
    public static string CsvNoKeyColumn => Resources.GetString(nameof(CsvNoKeyColumn))!;
    public static string CsvMissingKey => Resources.GetString(nameof(CsvMissingKey))!;
    public static string CsvUnknownMedia => Resources.GetString(nameof(CsvUnknownMedia))!;
    public static string CsvDuplicateRow => Resources.GetString(nameof(CsvDuplicateRow))!;
    public static string CsvInvalidYear => Resources.GetString(nameof(CsvInvalidYear))!;
    public static string CsvInvalidBpm => Resources.GetString(nameof(CsvInvalidBpm))!;
    public static string CsvInvalidIsrc => Resources.GetString(nameof(CsvInvalidIsrc))!;
    public static string CsvUnknownCategory => Resources.GetString(nameof(CsvUnknownCategory))!;
    public static string CsvAmbiguousCategory => Resources.GetString(nameof(CsvAmbiguousCategory))!;
    public static string CsvRowReference => Resources.GetString(nameof(CsvRowReference))!;
    public static string PlaylistReportTitle => Resources.GetString(nameof(PlaylistReportTitle))!;
    public static string PlaylistSummary => Resources.GetString(nameof(PlaylistSummary))!;
    public static string PlaylistAdded => Resources.GetString(nameof(PlaylistAdded))!;
    public static string PlaylistEmpty => Resources.GetString(nameof(PlaylistEmpty))!;
    public static string PlaylistUnreadable => Resources.GetString(nameof(PlaylistUnreadable))!;
    public static string PlaylistImportStatus => Resources.GetString(nameof(PlaylistImportStatus))!;
    public static string PlaylistMissing => Resources.GetString(nameof(PlaylistMissing))!;
    public static string PlaylistUnsupported => Resources.GetString(nameof(PlaylistUnsupported))!;
    public static string PlaylistRemote => Resources.GetString(nameof(PlaylistRemote))!;
    public static string PlaylistNotImported => Resources.GetString(nameof(PlaylistNotImported))!;
}

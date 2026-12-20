using AntennaLive.Library;

namespace AntennaLive.App;

/// <summary>Lignes des rapports d'import CSV (MED-24) et de playlist (MED-28).</summary>
internal static class TransferReports
{
    internal static string CsvSummary(MediaCsvPlan plan) => string.Format(TransferText.CsvSummary,
        plan.Updates.Count, plan.Unchanged, plan.Ignored, plan.Issues.Count(issue => issue.IsWarning));

    internal static IReadOnlyList<ReportRow> CsvRows(MediaCsvPlan plan) =>
    [
        .. plan.Issues.Select(issue => new ReportRow(
            issue.IsWarning ? TransferText.Warning : TransferText.Ignored,
            string.Format(TransferText.CsvRowReference, issue.Row, issue.Reference), CsvReason(issue)))
    ];

    internal static string CsvReason(MediaCsvIssue issue) => issue.Finding switch
    {
        MediaCsvFinding.NoKeyColumn => TransferText.CsvNoKeyColumn,
        MediaCsvFinding.MissingKey => TransferText.CsvMissingKey,
        MediaCsvFinding.UnknownMedia => TransferText.CsvUnknownMedia,
        MediaCsvFinding.DuplicateRow => TransferText.CsvDuplicateRow,
        MediaCsvFinding.InvalidYear => string.Format(TransferText.CsvInvalidYear, issue.Detail),
        MediaCsvFinding.InvalidBpm => string.Format(TransferText.CsvInvalidBpm, issue.Detail),
        MediaCsvFinding.InvalidIsrc => string.Format(TransferText.CsvInvalidIsrc, issue.Detail),
        MediaCsvFinding.UnknownCategory => string.Format(TransferText.CsvUnknownCategory, issue.Detail),
        MediaCsvFinding.AmbiguousCategory => string.Format(TransferText.CsvAmbiguousCategory, issue.Detail),
        _ => ""
    };

    internal static string PlaylistSummary(int files, IReadOnlyList<PlaylistIssue> issues) =>
        string.Format(TransferText.PlaylistSummary, files, issues.Count);

    internal static IReadOnlyList<ReportRow> PlaylistRows(IReadOnlyList<PlaylistIssue> issues) =>
    [
        .. issues.Select(issue => new ReportRow(TransferText.Ignored, issue.Reference, issue.Finding switch
        {
            PlaylistFinding.Missing => TransferText.PlaylistMissing,
            PlaylistFinding.Unsupported => TransferText.PlaylistUnsupported,
            PlaylistFinding.Remote => TransferText.PlaylistRemote,
            _ => TransferText.PlaylistNotImported
        }))
    ];
}

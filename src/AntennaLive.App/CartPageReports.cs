using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Résumé et lignes du rapport d'import d'une page du cart wall (CW-14).</summary>
internal static class CartPageReports
{
    internal static string Summary(CartPageImportPlan plan) => string.Format(CartWallText.PageReportSummary,
        plan.Name, plan.Layout.Columns, plan.Layout.Rows, plan.Assignments.Count, plan.Issues.Count);

    internal static IReadOnlyList<ReportRow> Rows(CartPageImportPlan plan) =>
    [
        .. plan.Issues.Select(issue => new ReportRow(CartWallText.PageReportIgnored,
            string.Format(CartWallText.PageReportCell, issue.Row + 1, issue.Column + 1, issue.Title), Reason(issue.Finding)))
    ];

    internal static string Reason(CartPageFinding finding) => finding switch
    {
        CartPageFinding.NotFound => CartWallText.PageNotFound,
        CartPageFinding.Ambiguous => CartWallText.PageAmbiguous,
        CartPageFinding.OutsideGrid => CartWallText.PageOutsideGrid,
        CartPageFinding.InvalidSettings => CartWallText.PageInvalidSettings,
        _ => CartWallText.PageDuplicateCell
    };
}

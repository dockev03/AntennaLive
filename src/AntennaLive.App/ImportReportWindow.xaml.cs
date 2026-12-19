using System.Windows;
using AntennaLive.Library;

namespace AntennaLive.App;

public partial class ImportReportWindow : Window
{
    internal ImportReportWindow(ImportResult report)
    {
        InitializeComponent();
        Summary.Text = LibraryText.FormatImport(report);
        Findings.ItemsSource = report.Issues.Select(issue => new FindingRow(
            issue.IsWarning ? LibraryText.Warning : LibraryText.Rejected,
            issue.Path, LibraryText.ImportReason(issue.Finding))).ToArray();
    }

    private sealed record FindingRow(string Severity, string Path, string Reason);
}

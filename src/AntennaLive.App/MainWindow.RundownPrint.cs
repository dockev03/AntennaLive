using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AntennaLive.Core;
using Microsoft.Win32;
using Serilog;

namespace AntennaLive.App;

/// <summary>Impression et PDF du conducteur de secours (CON-27, ADR-62). Aucun accès à la lecture : le papier est un instantané.</summary>
public partial class MainWindow
{
    /// <summary>Remplacées par les tests : ni boîte de dialogue ni imprimante.</summary>
    internal Func<string, string?> AskPdfPath { get; set; }
    internal Func<IReadOnlyList<IReadOnlyList<string>>, string, bool> PrintRundownPages { get; set; }

    private void RundownPrintClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var document = BuildRundownPrint();
            Error.Text = PrintRundownPages(RundownPrintLayout.Paginate(document), string.Format(RundownText.PrintJob, RundownName.Text))
                ? "" : Error.Text;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Warning("Impression du conducteur en échec : {ErrorType}", error.GetType().Name);
            Error.Text = RundownText.PrintFailed;
        }
    }

    private async void RundownExportPdfClick(object sender, RoutedEventArgs e)
    {
        var pages = RundownPrintLayout.Paginate(BuildRundownPrint());
        if (AskPdfPath(SafeFileName(RundownName.Text)) is not { } path)
            return;
        try
        {
            await File.WriteAllBytesAsync(path, PdfTextDocument.Write(RundownName.Text, pages), lifetime.Token);
            Error.Text = string.Format(RundownText.PdfSaved, Path.GetFileName(path));
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Export PDF du conducteur en échec : {ErrorType}", error.GetType().Name);
            Error.Text = RundownText.PdfFailed;
        }
    }

    private string? ShowPdfDialog(string fileName)
    {
        var dialog = new SaveFileDialog { Filter = RundownText.PdfFilter, DefaultExt = ".pdf", FileName = fileName + ".pdf" };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    /// <summary>Instantané des lignes visibles, dans l'ordre de l'écran : les lignes déjà jouées sont marquées, pas retirées.</summary>
    internal RundownPrintDocument BuildRundownPrint()
    {
        ObserveRundownStarts();
        RefreshRundownEstimates();
        var lines = new List<RundownPrintLine>();
        for (int i = 0; i < rundownRows.Count; i++)
        {
            var row = rundownRows[i];
            if (row.IsConcealed)
                continue;
            string title = row.IsTrack ? row.Title : $"{row.Badge} {row.Title}".Trim();
            string mark = string.Join(", ", new[] { row.IsTrack ? row.Badge : "", row.PriorityLabel }.Where(part => part.Length > 0));
            string transition = row.IsTrack ? RundownRow.Choices.First(choice => choice.Value == row.Transition).Label : "";
            lines.Add(new(Printable(row.Estimate), Printable(title), Printable(row.DurationText), Printable(transition), Printable(mark),
                i < rundownNext));
        }
        var labels = new RundownPrintLabels(RundownText.PrintLabelTime, RundownText.PrintLabelItem, RundownText.PrintLabelDuration,
            RundownText.PrintLabelNext, RundownText.PrintPlayedLegend, RundownText.PrintPage);
        return new(Printable(string.Format(RundownText.PrintTitle, RundownName.Text)),
            string.Format(CultureInfo.CurrentCulture, RundownText.PrintSubtitle, time.GetLocalNow()),
            lines, Printable($"{RundownRemaining.Text} · {RundownFinish.Text}"), labels);
    }

    /// <summary>Le papier et le PDF utilisent une police du système : « ≈ » devient « ~ », qui existe partout.</summary>
    private static string Printable(string text) => text.Replace('≈', '~');

    private static string SafeFileName(string name)
    {
        string clean = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)).Trim();
        return clean.Length == 0 ? "conducteur" : clean;
    }

    /// <summary>Une page papier par page de texte, en Courier New : les colonnes tombent comme dans le PDF.</summary>
    private bool PrintPages(IReadOnlyList<IReadOnlyList<string>> pages, string job)
    {
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true)
            return false;
        const double dip = 96.0 / 72.0;
        var size = new Size(PdfTextDocument.PageWidth * dip, PdfTextDocument.PageHeight * dip);
        var document = new System.Windows.Documents.FixedDocument();
        document.DocumentPaginator.PageSize = size;
        foreach (var lines in pages)
        {
            var text = new TextBlock
            {
                FontFamily = new FontFamily("Courier New"),
                FontSize = PdfTextDocument.FontSize * dip,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                LineHeight = PdfTextDocument.Leading * dip,
                Foreground = Brushes.Black,
                Text = string.Join('\n', lines),
                Margin = new Thickness(PdfTextDocument.Margin * dip)
            };
            var page = new FixedPage { Width = size.Width, Height = size.Height, Background = Brushes.White };
            page.Children.Add(text);
            var content = new PageContent();
            ((System.Windows.Markup.IAddChild)content).AddChild(page);
            document.Pages.Add(content);
        }
        dialog.PrintDocument(document.DocumentPaginator, job);
        return true;
    }
}

using System.Text;
using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class RundownPrintTests
{
    private static readonly RundownPrintLabels Labels = new("Heure", "Élément", "Durée", "Suite", "- : déjà joué", "Page {0}/{1}");

    private static RundownPrintDocument Document(params RundownPrintLine[] lines) =>
        new("Émission du matin", "Imprimé le 20/12/2026", lines, "Durée restante 1:02:03", Labels);

    private static RundownPrintLine Line(string text, bool played = false, string mark = "") =>
        new("08:00:00", text, "3:30", "Auto", mark, played);

    [Fact]
    public void EveryLineHasTheSameWidthAtMost()
    {
        var pages = RundownPrintLayout.Paginate(Document(Line("Mylène Farmer - Désenchantée", mark: "heure dure 08:30")));

        Assert.All(pages.SelectMany(page => page), line => Assert.True(line.Length <= RundownPrintLayout.CharsPerLine));
    }

    [Fact]
    public void AShortRundownFitsOnOnePageWithItsHeaderAndSummary()
    {
        var pages = RundownPrintLayout.Paginate(Document(Line("Premier titre"), Line("Second titre")));

        var page = Assert.Single(pages);
        Assert.Equal(RundownPrintLayout.LinesPerPage, page.Count);
        Assert.Equal("Émission du matin", page[0]);
        Assert.Contains("Heure", page[3]);
        Assert.Contains("Premier titre", page[5]);
        Assert.Contains("Durée restante 1:02:03", page[^1]);
        Assert.EndsWith("Page 1/1", page[^1]);
    }

    [Fact]
    public void ALongRundownIsSplitAcrossPagesAndEachPageIsNumbered()
    {
        var lines = Enumerable.Range(1, 120).Select(n => Line($"Titre {n}")).ToArray();

        var pages = RundownPrintLayout.Paginate(Document(lines));

        Assert.True(pages.Count >= 3);
        for (int n = 0; n < pages.Count; n++)
        {
            Assert.Equal(RundownPrintLayout.LinesPerPage, pages[n].Count);
            Assert.EndsWith($"Page {n + 1}/{pages.Count}", pages[n][^1]);
        }
        Assert.Contains("Titre 1 ", pages[0][5] + " ");
        Assert.Contains(pages.SelectMany(page => page), line => line.Contains("Titre 120"));
        Assert.Contains("Durée restante", pages[^1][^1]);
        Assert.DoesNotContain("Durée restante", pages[0][^1]);
    }

    [Fact]
    public void ALongTitleWrapsAndKeepsItsOtherColumnsOnTheFirstRow()
    {
        string title = string.Join(' ', Enumerable.Repeat("chronique", 12));

        var page = RundownPrintLayout.Paginate(Document(Line(title))).Single();

        var rows = page.Skip(5).TakeWhile(line => line.Length > 0).ToList();
        Assert.True(rows.Count >= 2);
        Assert.Contains("08:00:00", rows[0]);
        Assert.Contains("3:30", rows[0]);
        Assert.DoesNotContain("08:00:00", rows[1]);
        Assert.Equal(title, string.Join(' ', rows.Select(row => row.PadRight(RundownPrintLayout.CharsPerLine).Substring(14, 61).Trim())));
    }

    [Fact]
    public void APlayedLineIsMarkedInTheMargin()
    {
        var page = RundownPrintLayout.Paginate(Document(Line("Joué", played: true), Line("À venir"))).Single();

        Assert.StartsWith("- ", page[5]);
        Assert.StartsWith("  ", page[6]);
    }

    [Fact]
    public void ALineBreakInATitleDoesNotBreakTheLayout()
    {
        var page = RundownPrintLayout.Paginate(Document(Line("Deux\nlignes"))).Single();

        Assert.Contains("Deux lignes", page[5]);
    }

    [Fact]
    public void AnEmptyRundownStillGivesOnePage()
    {
        var pages = RundownPrintLayout.Paginate(Document());

        Assert.Single(pages);
    }

    [Fact]
    public void ThePdfIsWellFormedWithOnePageObjectPerPage()
    {
        var pages = RundownPrintLayout.Paginate(Document(Enumerable.Range(1, 120).Select(n => Line($"Titre {n}")).ToArray()));

        byte[] pdf = PdfTextDocument.Write("Émission", pages);
        string text = Encoding.Latin1.GetString(pdf);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.Equal(pages.Count, CountOf(text, "/Type /Page /"));
        Assert.Contains($"/Count {pages.Count}", text);
        int start = int.Parse(text[(text.LastIndexOf("startxref", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        Assert.StartsWith("xref", text[start..]);
    }

    [Fact]
    public void EveryCrossReferenceEntryPointsAtItsObject()
    {
        byte[] pdf = PdfTextDocument.Write("t", RundownPrintLayout.Paginate(Document(Line("a"), Line("b"))));
        string text = Encoding.Latin1.GetString(pdf);
        int xref = text.LastIndexOf("xref\n0 ", StringComparison.Ordinal);
        var entries = text[xref..].Split('\n').Skip(3).TakeWhile(line => line.EndsWith(" n ", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(entries);
        for (int i = 0; i < entries.Count; i++)
            Assert.StartsWith($"{i + 1} 0 obj", text[int.Parse(entries[i][..10])..]);
    }

    [Fact]
    public void AccentsAreWrittenInWinAnsiAndSpecialCharactersAreEscaped()
    {
        byte[] pdf = PdfTextDocument.Write("t", [["é à (a) \\ — œ 日"]]);
        string text = Encoding.Latin1.GetString(pdf);

        Assert.Contains("(\\351 \\340 \\(a\\) \\\\ \\227 \\234 ?)", text);
    }

    [Fact]
    public void TheSameInputGivesTheSameBytes()
    {
        var pages = RundownPrintLayout.Paginate(Document(Line("a")));

        Assert.Equal(PdfTextDocument.Write("t", pages), PdfTextDocument.Write("t", pages));
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }
}

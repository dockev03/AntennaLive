using System.Text;

namespace AntennaLive.Core;

/// <summary>Une ligne du conducteur telle qu'elle sort sur papier (CON-27).</summary>
/// <param name="Played">Déjà jouée ou à l'antenne : marquée dans la marge.</param>
public sealed record RundownPrintLine(string Time, string Text, string Duration, string Transition, string Mark, bool Played);

public sealed record RundownPrintLabels(string Time, string Item, string Duration, string Next, string PlayedLegend, string Page);

public sealed record RundownPrintDocument(string Title, string Subtitle, IReadOnlyList<RundownPrintLine> Lines, string Summary,
    RundownPrintLabels Labels);

/// <summary>
/// Mise en pages du conducteur de secours. Police à chasse fixe : les colonnes et les coupures de ligne sont exactes, sans table
/// de métriques, et le papier et le PDF sortent du même texte. Fonctions pures.
/// </summary>
public static class RundownPrintLayout
{
    public const int CharsPerLine = 92;
    public const int LinesPerPage = 56;

    private const int TimeWidth = 11;
    private const int DurationWidth = 7;
    private const int NextWidth = 8;
    private const int GutterWidth = 2;
    private const int HeaderLines = 5;
    private const int FooterLines = 2;

    private static int TextWidth => CharsPerLine - GutterWidth - TimeWidth - DurationWidth - NextWidth - 3;

    public static IReadOnlyList<IReadOnlyList<string>> Paginate(RundownPrintDocument document)
    {
        var body = new List<List<string>>();
        foreach (var line in document.Lines)
            body.Add(Render(line, document.Labels));
        int room = LinesPerPage - HeaderLines - FooterLines;
        var pages = new List<List<string>>();
        var current = new List<string>();
        foreach (var entry in body)
        {
            // Une ligne coupée en plusieurs reste d'un seul tenant sur la page.
            if (current.Count > 0 && current.Count + entry.Count > room)
            {
                pages.Add(current);
                current = [];
            }
            current.AddRange(entry);
        }
        pages.Add(current);

        var result = new List<IReadOnlyList<string>>(pages.Count);
        for (int n = 0; n < pages.Count; n++)
        {
            var page = new List<string>
            {
                Clip(document.Title),
                Clip(document.Subtitle),
                "",
                Row("", document.Labels.Time, document.Labels.Item, document.Labels.Duration, document.Labels.Next),
                new('-', CharsPerLine)
            };
            page.AddRange(pages[n]);
            while (page.Count < LinesPerPage - FooterLines)
                page.Add("");
            page.Add(new string('-', CharsPerLine));
            string left = n == pages.Count - 1 ? document.Summary : document.Labels.PlayedLegend;
            string right = string.Format(System.Globalization.CultureInfo.InvariantCulture, document.Labels.Page, n + 1, pages.Count);
            page.Add(Join(Clip(left, CharsPerLine - right.Length - 1), right));
            result.Add(page);
        }
        return result;
    }

    private static List<string> Render(RundownPrintLine line, RundownPrintLabels labels)
    {
        string text = string.IsNullOrEmpty(line.Mark) ? line.Text : $"{line.Text}  [{line.Mark}]";
        var chunks = Wrap(Clean(text), TextWidth);
        var rows = new List<string>(chunks.Count);
        for (int i = 0; i < chunks.Count; i++)
        {
            rows.Add(i == 0
                ? Row(line.Played ? "-" : "", Clean(line.Time), chunks[i], Clean(line.Duration), Clean(line.Transition))
                : Row("", "", chunks[i], "", ""));
        }
        return rows;
    }

    private static string Row(string gutter, string time, string text, string duration, string next) =>
        $"{Fit(gutter, GutterWidth)}{Fit(time, TimeWidth)} {Fit(text, TextWidth)} {Fit(duration, DurationWidth, right: true)} {Fit(next, NextWidth)}"
            .TrimEnd();

    private static string Fit(string value, int width, bool right = false)
    {
        value = Clip(value, width);
        return right ? value.PadLeft(width) : value.PadRight(width);
    }

    private static string Clip(string value, int width = CharsPerLine) =>
        value.Length <= width ? value : string.Concat(value.AsSpan(0, Math.Max(0, width - 1)), "~");

    private static string Join(string left, string right) =>
        left.PadRight(Math.Max(left.Length + 1, CharsPerLine - right.Length)) + right;

    /// <summary>Texte sur une ligne (sauts de ligne et tabulations deviennent des espaces).</summary>
    private static string Clean(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
            builder.Append(char.IsControl(c) ? ' ' : c);
        return builder.ToString().Trim();
    }

    private static List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string piece = word;
            while (piece.Length > width)
            {
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }
                lines.Add(piece[..width]);
                piece = piece[width..];
            }
            if (current.Length > 0 && current.Length + 1 + piece.Length > width)
            {
                lines.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0)
                current.Append(' ');
            current.Append(piece);
        }
        if (current.Length > 0 || lines.Count == 0)
            lines.Add(current.ToString());
        return lines;
    }
}

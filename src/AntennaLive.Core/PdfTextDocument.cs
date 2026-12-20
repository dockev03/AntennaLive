using System.Globalization;
using System.Text;

namespace AntennaLive.Core;

/// <summary>
/// PDF minimal pour le conducteur de secours (CON-27) : pages A4 de texte à chasse fixe (Courier, police standard du format,
/// rien à embarquer), accents en WinAnsi. Aucun paquet, aucune horloge : la sortie ne dépend que de l'entrée.
/// </summary>
public static class PdfTextDocument
{
    public const double PageWidth = 595.28;
    public const double PageHeight = 841.89;
    public const double Margin = 40;
    public const double FontSize = 9;
    public const double Leading = 12.4;

    private static readonly Dictionary<char, byte> WinAnsiExtras = new()
    {
        ['€'] = 0x80,
        ['‚'] = 0x82,
        ['„'] = 0x84,
        ['…'] = 0x85,
        ['‘'] = 0x91,
        ['’'] = 0x92,
        ['“'] = 0x93,
        ['”'] = 0x94,
        ['•'] = 0x95,
        ['–'] = 0x96,
        ['—'] = 0x97,
        ['Œ'] = 0x8C,
        ['œ'] = 0x9C,
        ['Š'] = 0x8A,
        ['š'] = 0x9A,
        ['Ž'] = 0x8E,
        ['ž'] = 0x9E,
        ['Ÿ'] = 0x9F
    };

    public static byte[] Write(string title, IReadOnlyList<IReadOnlyList<string>> pages)
    {
        // Objets : 1 catalogue, 2 pages, 3 police, 4 informations, puis (page, contenu) par page.
        var objects = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"),
            Ascii("<< /Type /Pages /Kids [" + string.Join(' ', Enumerable.Range(0, pages.Count)
                .Select(n => $"{5 + (n * 2)} 0 R")) + $"] /Count {pages.Count} >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"),
            Concat(Ascii("<< /Title "), Literal(title), Ascii(" /Producer (AntennaLive) >>"))
        };
        for (int n = 0; n < pages.Count; n++)
        {
            objects.Add(Ascii(string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth} {PageHeight}] /Resources << /Font << /F1 3 0 R >> >> /Contents {6 + (n * 2)} 0 R >>")));
            var content = Content(pages[n]);
            objects.Add(Concat(Ascii($"<< /Length {content.Length} >>\nstream\n"), content, Ascii("\nendstream")));
        }

        using var output = new MemoryStream();
        Write(output, "%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        var offsets = new List<int>(objects.Count);
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add((int)output.Length);
            Write(output, $"{i + 1} 0 obj\n");
            output.Write(objects[i]);
            Write(output, "\nendobj\n");
        }
        int xref = (int)output.Length;
        var table = new StringBuilder();
        table.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
            table.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        table.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 4 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Write(output, table.ToString());
        return output.ToArray();
    }

    private static byte[] Content(IReadOnlyList<string> lines)
    {
        using var stream = new MemoryStream();
        Write(stream, string.Create(CultureInfo.InvariantCulture,
            $"BT\n/F1 {FontSize} Tf\n{Leading} TL\n{Margin} {PageHeight - Margin - FontSize} Td\n"));
        foreach (string line in lines)
        {
            stream.Write(Literal(line));
            Write(stream, " Tj\nT*\n");
        }
        Write(stream, "ET");
        return stream.ToArray();
    }

    /// <summary>Chaîne littérale PDF en WinAnsi ; un caractère hors de la page de codes devient « ? ».</summary>
    private static byte[] Literal(string text)
    {
        var bytes = new List<byte> { (byte)'(' };
        foreach (char c in text)
        {
            byte code = c is >= ' ' and < '\u007f' or >= '\u00a0' and <= '\u00ff' ? (byte)c
                : WinAnsiExtras.TryGetValue(c, out byte extra) ? extra : (byte)'?';
            if (code is (byte)'(' or (byte)')' or (byte)'\\')
            {
                bytes.Add((byte)'\\');
                bytes.Add(code);
            }
            else if (code < 0x20 || code >= 0x7f)
                bytes.AddRange(Ascii($"\\{Convert.ToString(code, 8).PadLeft(3, '0')}"));
            else
                bytes.Add(code);
        }
        bytes.Add((byte)')');
        return [.. bytes];
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    private static void Write(Stream stream, string text) => stream.Write(Encoding.Latin1.GetBytes(text));

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(part => part)];
}

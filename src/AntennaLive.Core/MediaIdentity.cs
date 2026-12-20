using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AntennaLive.Core;

/// <summary>Titre sans sa mention de version, et cette mention (« Radio Edit », « Remix »…) si elle existe (MED-27).</summary>
public readonly record struct TitleVersion(string BaseTitle, string? Mark);

/// <summary>
/// Identité d'un titre pour la détection des doublons et le regroupement des versions (MED-23, MED-27) : comparaison
/// sans casse, sans accents ni ponctuation. Une mention de version fait partie de l'identité d'un doublon (« Titre » et
/// « Titre (Radio Edit) » sont deux versions, pas deux copies) mais pas de celle d'une œuvre.
/// </summary>
public static partial class MediaIdentity
{
    // Mots (normalisés) qui font d'un groupe entre parenthèses ou après un tiret une mention de version.
    private static readonly HashSet<string> VersionWords = new(StringComparer.Ordinal)
    {
        "radio", "edit", "extended", "extend", "long", "longue", "short", "courte", "remix", "mix", "version",
        "instrumental", "acoustic", "acoustique", "live", "remaster", "remastered", "remasterise", "club", "dub",
        "demo", "single", "album", "original", "reprise", "karaoke", "unplugged", "mono", "stereo"
    };

    [GeneratedRegex(@"\s*[\(\[]([^\(\)\[\]]*)[\)\]]\s*$")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"\s+[-–—]\s+([^-–—]+)$")]
    private static partial Regex Dashed();

    /// <summary>Minuscules, sans accents, lettres et chiffres séparés par une seule espace ; vide si rien ne reste.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var builder = new StringBuilder(text.Length);
        bool pendingSpace = false;
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsLetterOrDigit(c))
            {
                if (pendingSpace && builder.Length > 0)
                    builder.Append(' ');
                pendingSpace = false;
                builder.Append(char.ToLowerInvariant(c));
            }
            else
                pendingSpace = true;
        }
        return builder.ToString().Replace("œ", "oe", StringComparison.Ordinal).Replace("æ", "ae", StringComparison.Ordinal);
    }

    /// <summary>Clé « artiste + titre » d'un doublon ; <c>null</c> sans artiste ou sans titre (trop vague pour conclure).</summary>
    public static string? DuplicateKey(string? artist, string? title)
    {
        string a = Normalize(artist), t = Normalize(title);
        return a.Length == 0 || t.Length == 0 ? null : a + "\n" + t;
    }

    /// <summary>Clé « artiste + titre sans mention de version » d'une œuvre ; <c>null</c> sans artiste ou sans titre.</summary>
    public static string? WorkKey(string? artist, string? title)
    {
        string a = Normalize(artist), t = Normalize(SplitVersion(title ?? "").BaseTitle);
        return a.Length == 0 || t.Length == 0 ? null : a + "\n" + t;
    }

    public static TitleVersion SplitVersion(string title)
    {
        string current = title.Trim();
        var marks = new List<string>();
        while (true)
        {
            var match = Bracketed().Match(current);
            if (!match.Success || !IsVersionMark(match.Groups[1].Value))
                match = Dashed().Match(current);
            if (!match.Success || !IsVersionMark(match.Groups[1].Value) || match.Index == 0)
                break;
            marks.Insert(0, match.Groups[1].Value.Trim());
            current = current[..match.Index].TrimEnd();
        }
        return new(current, marks.Count == 0 ? null : string.Join(", ", marks));
    }

    private static bool IsVersionMark(string text) =>
        Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(VersionWords.Contains);
}

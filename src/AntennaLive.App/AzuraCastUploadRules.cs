using System.Globalization;
using System.IO;
using System.Text;

namespace AntennaLive.App;

/// <summary>Règles de l'envoi vers AzuraCast (AZC-10, ADR-78), sans réseau ni base.</summary>
internal static class AzuraCastUploadRules
{
    public const string DefaultFolder = "antennalive";
    public const int MaxFolder = 200;
    private const int MaxName = 120;

    /// <summary>
    /// Nom envoyé à AzuraCast. Celui-ci renomme les fichiers reçus (minuscules, espaces et ponctuation) : un nom réduit à
    /// « a-z 0-9 _ - » en ressort inchangé, ce qui donne le chemin final à vérifier.
    /// </summary>
    public static string FileName(string? artist, string title, string localPath, long mediaId)
    {
        var parts = new[] { Clean(artist), Clean(title) }.Where(part => part.Length > 0);
        string name = string.Join("_-_", parts);
        if (name.Length > MaxName)
            name = name[..MaxName].TrimEnd('_', '-');
        if (name.Length == 0)
            name = "titre_" + mediaId.ToString(CultureInfo.InvariantCulture);
        return name + Path.GetExtension(localPath).ToLowerInvariant();
    }

    private static string Clean(string? text)
    {
        var result = new StringBuilder();
        foreach (char c in (text ?? "").ToLowerInvariant().Replace("œ", "oe").Replace("æ", "ae")
                     .Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            if (char.IsAsciiLetterOrDigit(c) || c == '-')
                result.Append(c);
            else if (result.Length > 0 && result[^1] != '_')
                result.Append('_');
        }
        return result.ToString().Trim('_', '-');
    }

    /// <summary>Dossier de destination dans AzuraCast : sous-dossiers permis, lettres sans accent, chiffres, « _ » et « - ».</summary>
    public static bool IsFolder(string folder) => folder.Length is > 0 and <= MaxFolder &&
        folder.Split('/').All(part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));

    /// <summary>Durées à 1 s près ; une durée qu'AzuraCast ne donne pas n'écarte rien.</summary>
    public static bool SameLength(TimeSpan local, long? remoteTicks) => remoteTicks is not long ticks ||
        (TimeSpan.FromTicks(ticks) - local).Duration() <= AzuraCastLibraryRules.LengthTolerance;
}

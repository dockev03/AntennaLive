namespace AntennaLive.Core;

/// <summary>Une entrée de playlist (MED-28) : chemin local absolu et titre annoncé par la playlist, s'il y en a un.</summary>
public sealed record PlaylistEntry(string Path, string? Title);

/// <summary>Contenu d'une playlist : les entrées locales dans l'ordre, et les adresses réseau ou chemins invalides ignorés.</summary>
public sealed record PlaylistContent(IReadOnlyList<PlaylistEntry> Entries, IReadOnlyList<string> Ignored);

/// <summary>Lecture des playlists M3U, M3U8 et PLS (MED-28), sans accès disque.</summary>
public static class PlaylistParser
{
    public static bool IsSupported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".m3u" or ".m3u8" or ".pls";

    public static bool IsPls(string path) => string.Equals(Path.GetExtension(path), ".pls", StringComparison.OrdinalIgnoreCase);

    /// <summary>Entrées de <paramref name="text"/> ; les chemins relatifs sont résolus depuis <paramref name="baseDirectory"/>.</summary>
    public static PlaylistContent Parse(string text, bool isPls, string baseDirectory)
    {
        var raw = isPls ? ParsePls(text) : ParseM3u(text);
        var entries = new List<PlaylistEntry>();
        var ignored = new List<string>();
        foreach (var (location, title) in raw)
        {
            if (Local(location, baseDirectory) is { } path)
                entries.Add(new PlaylistEntry(path, title));
            else
                ignored.Add(location);
        }
        return new PlaylistContent(entries, ignored);
    }

    private static List<(string Location, string? Title)> ParseM3u(string text)
    {
        var result = new List<(string, string?)>();
        string? title = null;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith('#'))
            {
                if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase) && line.IndexOf(',') is >= 0 and var comma)
                    title = Blank(line[(comma + 1)..]);
                continue;
            }
            result.Add((line, title));
            title = null;
        }
        return result;
    }

    private static List<(string Location, string? Title)> ParsePls(string text)
    {
        var files = new SortedDictionary<int, string>();
        var titles = new Dictionary<int, string>();
        foreach (var line in Lines(text))
        {
            int equals = line.IndexOf('=');
            if (equals <= 0)
                continue;
            var key = line[..equals].Trim();
            var value = line[(equals + 1)..].Trim();
            if (value.Length == 0)
                continue;
            if (Index(key, "File") is { } file)
                files[file] = value;
            else if (Index(key, "Title") is { } title)
                titles[title] = value;
        }
        return [.. files.Select(pair => (pair.Value, titles.GetValueOrDefault(pair.Key)))];

        static int? Index(string key, string prefix) =>
            key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(key[prefix.Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)
                ? index : null;
    }

    private static IEnumerable<string> Lines(string text)
    {
        if (text.StartsWith('\uFEFF'))
            text = text[1..];
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length > 0)
                yield return line;
        }
    }

    private static string? Blank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // null : adresse réseau (http, https, mms...) ou chemin invalide, qu'on ne peut ni lire ni importer.
    private static string? Local(string location, string baseDirectory)
    {
        if (location.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(location, UriKind.Absolute, out var uri) || !uri.IsFile)
                return null;
            location = uri.LocalPath;
        }
        else if (location.Contains("://", StringComparison.Ordinal))
            return null;

        if (Path.DirectorySeparatorChar == '/')
            location = location.Replace('\\', '/');
        try
        {
            return Path.GetFullPath(Path.IsPathRooted(location) ? location : Path.Combine(baseDirectory, location));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }
}

using System.Text;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

public enum PlaylistFinding { Missing, Unsupported, Remote, NotImported }

public sealed record PlaylistIssue(string Reference, PlaylistFinding Finding);

/// <summary>Fichiers audio d'une playlist (dans l'ordre, doublons compris) et ce qui n'a pas pu l'être.</summary>
public sealed record PlaylistFiles(IReadOnlyList<string> Files, IReadOnlyList<PlaylistIssue> Issues);

/// <summary>Titres d'une playlist retrouvés dans la médiathèque, dans l'ordre, doublons compris.</summary>
public sealed record PlaylistTracks(IReadOnlyList<MediaItem> Items, IReadOnlyList<PlaylistIssue> Issues);

/// <summary>Lecture des playlists M3U / M3U8 / PLS et mise en regard de la médiathèque (MED-28).</summary>
public sealed class PlaylistLoader(ExplorerMediaDrop drop)
{
    /// <summary>Fichiers audio existants de la playlist ; les autres entrées sont signalées, jamais fatales.</summary>
    public async Task<PlaylistFiles> ListFilesAsync(string playlistPath, CancellationToken token)
    {
        var bytes = await File.ReadAllBytesAsync(playlistPath, token).ConfigureAwait(false);
        var content = PlaylistParser.Parse(Decode(bytes, playlistPath), PlaylistParser.IsPls(playlistPath),
            Path.GetDirectoryName(Path.GetFullPath(playlistPath))!);

        var issues = content.Ignored.Select(location => new PlaylistIssue(location, PlaylistFinding.Remote)).ToList();
        var files = new List<string>();
        foreach (var entry in content.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!MediaImporter.SupportsFile(entry.Path))
                issues.Add(new(entry.Path, PlaylistFinding.Unsupported));
            else if (!File.Exists(entry.Path))
                issues.Add(new(entry.Path, PlaylistFinding.Missing));
            else
                files.Add(entry.Path);
        }
        return new PlaylistFiles(files, issues);
    }

    /// <summary>Les titres de la playlist pour le conducteur ; ceux que la médiathèque ne connaît pas sont importés à la volée.</summary>
    public async Task<PlaylistTracks> ResolveAsync(string playlistPath, CancellationToken token)
    {
        var listed = await ListFilesAsync(playlistPath, token).ConfigureAwait(false);
        var resolved = (await drop.ResolveAsync(listed.Files, token).ConfigureAwait(false))
            .ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
        var issues = listed.Issues.ToList();
        var items = new List<MediaItem>();
        foreach (var file in listed.Files)
        {
            if (resolved.TryGetValue(Path.GetFullPath(file), out var item))
                items.Add(item);
            else
                issues.Add(new(file, PlaylistFinding.NotImported));
        }
        return new PlaylistTracks(items, issues);
    }

    // UTF-8 s'il l'est valablement (toujours pour .m3u8), sinon Windows-1252, encodage historique des .m3u et .pls.
    public static string Decode(byte[] bytes, string path)
    {
        if (Path.GetExtension(path).Equals(".m3u8", StringComparison.OrdinalIgnoreCase))
            return Encoding.UTF8.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(bytes);
        }
    }
}

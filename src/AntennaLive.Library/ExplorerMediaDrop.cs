using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

public sealed class ExplorerMediaDrop(MediaRepository media, MediaImporter importer)
{
    public async Task<IReadOnlyList<MediaItem>> ResolveAsync(IReadOnlyList<string> paths, CancellationToken token)
    {
        var files = await Task.Run(() => paths.Where(MediaImporter.SupportsFile).Where(File.Exists)
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), token)
            .ConfigureAwait(false);
        if (files.Length == 0)
            return [];

        var resolved = (await media.FindPathsAsync(files, token).ConfigureAwait(false))
            .ToDictionary(item => item.Path, StringComparer.OrdinalIgnoreCase);
        var unknown = files.Where(path => !resolved.ContainsKey(path)).ToArray();
        if (unknown.Length > 0)
        {
            await importer.ImportNewFilesAsync(unknown, null, token).ConfigureAwait(false);
            foreach (var item in await media.FindPathsAsync(unknown, token).ConfigureAwait(false))
                resolved[item.Path] = item;
        }
        return [.. files.Where(resolved.ContainsKey).Select(path => resolved[path])];
    }
}

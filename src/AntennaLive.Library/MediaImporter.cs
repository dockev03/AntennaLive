using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

public sealed record ImportResult(int Saved, int Skipped, int Failed);

public sealed class MediaImporter(MediaRepository media)
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".aac", ".m4a", ".ogg"
    };

    public static bool SupportsFile(string path) => Extensions.Contains(Path.GetExtension(path));

    // Directory enumeration and TagLib are synchronous. Keep both off the caller's thread.
    public Task<ImportResult> ImportAsync(IReadOnlyList<string> paths, long? categoryId,
        IProgress<ImportResult>? progress, CancellationToken token) => ImportAsync(paths, categoryId, progress, false, token);

    internal Task<ImportResult> ImportNewFilesAsync(IReadOnlyList<string> paths, long? categoryId, CancellationToken token) =>
        ImportAsync(paths, categoryId, null, true, token);

    private Task<ImportResult> ImportAsync(IReadOnlyList<string> paths, long? categoryId,
        IProgress<ImportResult>? progress, bool newFilesOnly, CancellationToken token) => Task.Run(async () =>
    {
        const int batchSize = 64;
        var batch = new List<MediaItem>(batchSize);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(paths);
        int saved = 0, skipped = 0, failed = 0;
        while (pending.TryPop(out string? path))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                if (!visited.Add(path))
                    continue;

                var attributes = File.GetAttributes(path);
                if (attributes.HasFlag(FileAttributes.Directory))
                {
                    if (newFilesOnly || attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        skipped++;
                        continue;
                    }
                    foreach (string entry in Directory.EnumerateFileSystemEntries(path))
                    {
                        token.ThrowIfCancellationRequested();
                        pending.Push(entry);
                    }
                    continue;
                }

                if (!SupportsFile(path))
                {
                    skipped++;
                    continue;
                }

                batch.Add(AudioMetadata.Read(path, categoryId, token));
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                // A single unreadable directory or malformed tag must not discard the rest of the drop.
                failed++;
            }

            if (batch.Count == batchSize)
            {
                await SaveAsync();
                progress?.Report(new ImportResult(saved, skipped, failed));
            }
        }

        token.ThrowIfCancellationRequested();
        if (batch.Count > 0)
            await SaveAsync();
        return new ImportResult(saved, skipped, failed);

        async Task SaveAsync()
        {
            if (newFilesOnly)
            {
                int added = await media.AddNewBatchAsync(batch, token);
                saved += added;
                skipped += batch.Count - added;
            }
            else
            {
                await media.SaveBatchAsync(batch, token);
                saved += batch.Count;
            }
            batch.Clear();
        }
    }, token);
}

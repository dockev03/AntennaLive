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

    // Directory enumeration and TagLib are synchronous. Keep both off the caller's thread.
    public Task<ImportResult> ImportAsync(IReadOnlyList<string> paths, long? categoryId,
        IProgress<ImportResult>? progress, CancellationToken token) => Task.Run(async () =>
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
                    if (attributes.HasFlag(FileAttributes.ReparsePoint))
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

                if (!Extensions.Contains(Path.GetExtension(path)))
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
                await media.SaveBatchAsync(batch, token);
                saved += batch.Count;
                batch.Clear();
                progress?.Report(new ImportResult(saved, skipped, failed));
            }
        }

        token.ThrowIfCancellationRequested();
        if (batch.Count > 0)
            await media.SaveBatchAsync(batch, token);
        return new ImportResult(saved + batch.Count, skipped, failed);
    }, token);
}

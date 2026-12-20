using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Library;

public sealed record ImportResult(int Saved, int Skipped, int Failed)
{
    public IReadOnlyList<ImportIssue> Issues { get; init; } = [];
    public bool IsCancelled { get; init; }
}

public sealed class MediaImporter(MediaRepository media)
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".wav", ".mp3", ".flac", ".aac", ".m4a", ".ogg"
    };

    private ImportResult? latestReport;
    public ImportResult? LatestReport => Volatile.Read(ref latestReport);

    public static bool SupportsFile(string path) => Extensions.Contains(Path.GetExtension(path));

    // Directory enumeration, metadata and decoding run off the caller's thread.
    public Task<ImportResult> ImportAsync(IReadOnlyList<string> paths, long? categoryId,
        IProgress<ImportResult>? progress, CancellationToken token) => ImportAsync(paths, categoryId, progress, false, token);

    internal Task<ImportResult> ImportNewFilesAsync(IReadOnlyList<string> paths, long? categoryId, CancellationToken token) =>
        ImportAsync(paths, categoryId, null, true, token);

    private Task<ImportResult> ImportAsync(IReadOnlyList<string> paths, long? categoryId,
        IProgress<ImportResult>? progress, bool newFilesOnly, CancellationToken token) => Task.Run(async () =>
    {
        const int batchSize = 64;
        var batch = new List<MediaItem>(batchSize);
        var issues = new List<ImportIssue>();
        var batchWarnings = new List<ImportIssue>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? knownTitles = null;
        var pending = new Stack<string>(paths);
        int saved = 0, skipped = 0, failed = 0;
        try
        {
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

                    var checkedMedia = ImportCheck.Read(path, categoryId, token);
                    batch.Add(checkedMedia.Item);
                    batchWarnings.AddRange(checkedMedia.Warnings);
                    knownTitles ??= await KnownTitlesAsync();
                    if (MediaIdentity.DuplicateKey(checkedMedia.Item.Artist, checkedMedia.Item.Title) is { } key &&
                        !knownTitles.TryAdd(key, checkedMedia.Item.Path) &&
                        !string.Equals(knownTitles[key], checkedMedia.Item.Path, StringComparison.OrdinalIgnoreCase))
                        batchWarnings.Add(new(checkedMedia.Item.Path, ImportFinding.PossibleDuplicate, true));
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    // A single unreadable directory or malformed tag must not discard the rest of the drop.
                    issues.Add(new(path, ImportCheck.Reason(ex)));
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
            return Publish(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Publish(true);
            throw;
        }

        ImportResult Publish(bool cancelled)
        {
            var report = new ImportResult(saved, skipped, failed)
            {
                Issues = issues.AsReadOnly(),
                IsCancelled = cancelled
            };
            Volatile.Write(ref latestReport, report);
            return report;
        }

        // Titres déjà connus (MED-23) ; une base illisible ne gêne pas l'import, elle le prive seulement de l'avertissement.
        async Task<Dictionary<string, string>> KnownTitlesAsync()
        {
            var known = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (var row in await media.ListIdentitiesAsync(token))
                    if (MediaIdentity.DuplicateKey(row.Artist, row.Title) is { } key)
                        known.TryAdd(key, row.Path);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { }
            return known;
        }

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
            issues.AddRange(batchWarnings);
            batchWarnings.Clear();
            batch.Clear();
        }
    }, token);
}

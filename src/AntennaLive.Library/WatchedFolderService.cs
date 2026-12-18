using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.Library;

public sealed record WatchedFolder(string Path, long? CategoryId);

public enum WatchedFolderState { Scanning, Watching, Unavailable, ImportFailed }

public sealed class WatchedFolderService(SettingRepository settings, CategoryRepository categories,
    MediaRepository media, MediaImporter importer, TimeProvider time)
{
    internal const string SettingsKey = "library.watchedFolders.v1";
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Reconcile = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim configuration = new(1, 1);
    private IReadOnlyList<WatchedFolder> folders = [];
    private IReadOnlyDictionary<string, WatchedFolderState> states = new Dictionary<string, WatchedFolderState>();
    private long revision;

    public IReadOnlyList<WatchedFolder> Folders => Volatile.Read(ref folders);
    public IReadOnlyDictionary<string, WatchedFolderState> States => Volatile.Read(ref states);
    public long Revision => Interlocked.Read(ref revision);

    public async Task LoadAsync(CancellationToken token)
    {
        if (await settings.GetAsync(SettingsKey, token).ConfigureAwait(false) is not { } json)
            return;
        var loaded = JsonSerializer.Deserialize<WatchedFolder?[]>(json) ?? [];
        Volatile.Write(ref folders, Array.AsReadOnly(loaded.OfType<WatchedFolder>()
            .Where(item => !string.IsNullOrWhiteSpace(item.Path) && Path.IsPathFullyQualified(item.Path))
            .DistinctBy(item => item.Path, StringComparer.OrdinalIgnoreCase).ToArray()));
    }

    public Task AddAsync(string path, long? categoryId, CancellationToken token)
    {
        var folder = new WatchedFolder(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), categoryId);
        return ChangeAsync(current => [.. current.Where(item => !SamePath(item.Path, folder.Path)), folder], token);
    }

    public Task RemoveAsync(string path, CancellationToken token) =>
        ChangeAsync(current => [.. current.Where(item => !SamePath(item.Path, path))], token);

    private async Task ChangeAsync(Func<IReadOnlyList<WatchedFolder>, WatchedFolder[]> change, CancellationToken token)
    {
        await configuration.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var next = change(Folders);
            await settings.SetAsync(SettingsKey, JsonSerializer.Serialize(next), token).ConfigureAwait(false);
            Volatile.Write(ref folders, Array.AsReadOnly(next));
        }
        finally { configuration.Release(); }
    }

    public async Task RunAsync(CancellationToken token)
    {
        var watches = new Dictionary<string, FolderWatch>(StringComparer.OrdinalIgnoreCase);
        try
        {
            while (!token.IsCancellationRequested)
            {
                var current = Folders;
                foreach (var path in watches.Keys.Where(path => !current.Any(folder => SamePath(path, folder.Path))).ToArray())
                {
                    watches[path].Dispose();
                    watches.Remove(path);
                }

                foreach (var folder in current)
                {
                    if (!watches.TryGetValue(folder.Path, out var watch))
                        watches.Add(folder.Path, watch = new FolderWatch());
                    try
                    {
                        if (watch.NeedsScan(time.GetTimestamp(), time))
                            await ScanAsync(folder, watch, token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                    {
                        watch.State = WatchedFolderState.Unavailable;
                        watch.ResetWatcher();
                    }
                }
                Volatile.Write(ref states, watches.ToDictionary(pair => pair.Key, pair => pair.Value.State,
                    StringComparer.OrdinalIgnoreCase));
                await Task.Delay(Interval, time, token).ConfigureAwait(false);
            }
        }
        finally
        {
            foreach (var watch in watches.Values)
                watch.Dispose();
        }
    }

    private async Task ScanAsync(WatchedFolder folder, FolderWatch watch, CancellationToken token)
    {
        watch.EnsureWatcher(folder.Path);
        // Ne pas suivre les jonctions. Une erreur de parcours déclenche un nouvel essai du dossier.
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        };
        var paths = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder.Path, "*", options))
        {
            token.ThrowIfCancellationRequested();
            if (MediaImporter.SupportsFile(path))
                paths.Add(path);
        }
        var known = await media.KnownPathsAsync(paths, token).ConfigureAwait(false);
        var previous = watch.Pending;
        watch.Pending = new(StringComparer.OrdinalIgnoreCase);
        watch.State = WatchedFolderState.Watching;
        long? target = folder.CategoryId;
        if (target is not null && !(await categories.ListAsync(token).ConfigureAwait(false)).Any(category => category.Id == target))
            target = null;

        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            if (known.Contains(path) || !Folders.Contains(folder))
                continue;
            try
            {
                var file = new FileInfo(path);
                var stamp = (file.Length, file.LastWriteTimeUtc);
                if (!previous.TryGetValue(path, out var last) || last != stamp)
                {
                    watch.Pending[path] = stamp;
                    continue;
                }

                // Autorise la lecture de tags en parallèle, tout en excluant les écritures jusqu'à la fin de l'import.
                using var stable = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var result = await importer.ImportNewFilesAsync([path], target, token).ConfigureAwait(false);
                if (result.Saved > 0)
                    Interlocked.Increment(ref revision);
                else if (result.Failed > 0)
                    watch.State = WatchedFolderState.ImportFailed;
            }
            catch (IOException)
            {
                // Copie en cours ou fichier déplacé entre l'énumération et l'ouverture.
                if (previous.TryGetValue(path, out var last))
                    watch.Pending[path] = last;
            }
            catch (UnauthorizedAccessException)
            {
                watch.State = WatchedFolderState.ImportFailed;
            }
        }
    }

    private static bool SamePath(string first, string second) =>
        StringComparer.OrdinalIgnoreCase.Equals(first, second);

    private sealed class FolderWatch : IDisposable
    {
        private FileSystemWatcher? watcher;
        private int changed = 1;
        private int failed;
        private long scannedAt;
        public Dictionary<string, (long Length, DateTime WriteTime)> Pending { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public WatchedFolderState State { get; set; } = WatchedFolderState.Scanning;

        public bool NeedsScan(long timestamp, TimeProvider time)
        {
            if (Interlocked.Exchange(ref changed, 0) == 0 && Pending.Count == 0 &&
                time.GetElapsedTime(scannedAt, timestamp) < Reconcile)
                return false;
            scannedAt = timestamp;
            return true;
        }

        public void EnsureWatcher(string path)
        {
            if (Interlocked.Exchange(ref failed, 0) != 0)
                ResetWatcher();
            if (watcher is not null)
                return;
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("A watched folder cannot be a directory link.");
            watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
            };
            watcher.Created += (_, _) => MarkChanged();
            watcher.Changed += (_, _) => MarkChanged();
            watcher.Renamed += (_, _) => MarkChanged();
            watcher.Error += (_, _) =>
            {
                Interlocked.Exchange(ref failed, 1);
                MarkChanged();
            };
            watcher.EnableRaisingEvents = true;
        }

        private void MarkChanged() => Interlocked.Exchange(ref changed, 1);

        public void ResetWatcher()
        {
            watcher?.Dispose();
            watcher = null;
        }

        public void Dispose() => ResetWatcher();
    }
}

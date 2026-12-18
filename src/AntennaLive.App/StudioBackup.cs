using System.IO;
using System.IO.Compression;
using AntennaLive.Data;

namespace AntennaLive.App;

internal sealed class StudioBackup(string directory, StudioDatabase database)
{
    internal const string DatabaseName = "studio.db";
    private const string VersionEntry = "antennalive-backup-v1";
    private readonly SemaphoreSlim operations = new(1, 1);

    internal Task SaveAsync(string destination, CancellationToken token) =>
        RunAsync(async () =>
        {
            if (!string.Equals(Path.GetExtension(destination), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            var workspace = Directory.CreateTempSubdirectory("AntennaLive-");
            var snapshot = Path.Combine(workspace.FullName, DatabaseName);
            var temporaryArchive = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await database.BackupAsync(snapshot, token).ConfigureAwait(false);
                var charter = await StationCharter.LoadAsync(directory, Strings.Title, token).ConfigureAwait(false);
                using (var archive = ZipFile.Open(temporaryArchive, ZipArchiveMode.Create))
                {
                    archive.CreateEntry(VersionEntry);
                    archive.CreateEntryFromFile(snapshot, DatabaseName);
                    var configuration = Path.Combine(directory, StationCharter.FileName);
                    if (File.Exists(configuration))
                        archive.CreateEntryFromFile(configuration, StationCharter.FileName);
                    if (charter.Identity.LogoPath is { } logo)
                        archive.CreateEntryFromFile(logo, Path.GetFileName(logo));
                }
                token.ThrowIfCancellationRequested();
                File.Move(temporaryArchive, destination, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryArchive);
                workspace.Delete(recursive: true);
            }
        }, token);

    internal async Task<string> PrepareRestoreAsync(string source, CancellationToken token)
    {
        var sibling = Path.Combine(directory, ".restore-stage-" + Guid.NewGuid().ToString("N"));
        try
        {
            await RunAsync(async () =>
            {
                var incoming = Directory.CreateDirectory(Path.Combine(sibling, StudioRestore.Incoming));
                await ExtractAsync(source, incoming.FullName, token).ConfigureAwait(false);
                var snapshot = Path.Combine(incoming.FullName, DatabaseName);
                await StudioDatabase.ValidateBackupAsync(snapshot, token).ConfigureAwait(false);
                File.Delete(snapshot + "-shm");
                File.Delete(snapshot + "-wal");
                token.ThrowIfCancellationRequested();
            }, token).ConfigureAwait(false);
            return sibling;
        }
        catch
        {
            await DiscardAsync(sibling).ConfigureAwait(false);
            throw;
        }
    }

    internal void ScheduleRestore(string prepared) => Directory.Move(prepared, StudioRestore.PendingPath(directory));

    internal static Task DiscardAsync(string prepared) => Task.Run(() =>
    {
        if (Directory.Exists(prepared))
            Directory.Delete(prepared, recursive: true);
    });

    private Task RunAsync(Func<Task> operation, CancellationToken token) => Task.Run(async () =>
    {
        await operations.WaitAsync(token).ConfigureAwait(false);
        try { await operation().ConfigureAwait(false); }
        finally { operations.Release(); }
    }, token);

    private static async Task ExtractAsync(string source, string destination, CancellationToken token)
    {
        using var archive = ZipFile.OpenRead(source);
        var entries = archive.Entries.ToDictionary(entry => entry.FullName, StringComparer.OrdinalIgnoreCase);
        if (entries.Count is < 2 or > 4 || !entries.Remove(VersionEntry, out var version) || version.Length != 0
            || !entries.ContainsKey(DatabaseName))
            throw new InvalidDataException("Invalid backup archive.");

        string? logoName = null;
        foreach (var (name, entry) in entries)
        {
            if (string.Equals(name, DatabaseName, StringComparison.OrdinalIgnoreCase))
                await ExtractEntryAsync(entry, Path.Combine(destination, DatabaseName), token).ConfigureAwait(false);
            else if (string.Equals(name, StationCharter.FileName, StringComparison.OrdinalIgnoreCase) && entry.Length <= 1024 * 1024)
                await ExtractEntryAsync(entry, Path.Combine(destination, StationCharter.FileName), token).ConfigureAwait(false);
            else if (logoName is null && Path.GetFileName(name) == name && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && entry.Length is > 0 and <= StationCharter.MaxLogoBytes)
            {
                logoName = name;
                await ExtractEntryAsync(entry, Path.Combine(destination, name), token).ConfigureAwait(false);
            }
            else
                throw new InvalidDataException("Unexpected backup entry.");
        }

        if (logoName is not null)
        {
            var charter = await StationCharter.LoadAsync(destination, Strings.Title, token).ConfigureAwait(false);
            if (!string.Equals(Path.GetFileName(charter.Identity.LogoPath), logoName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unreferenced logo.");
        }
    }

    private static async Task ExtractEntryAsync(ZipArchiveEntry entry, string destination, CancellationToken token)
    {
        await using var input = entry.Open();
        await using var output = File.Open(destination, FileMode.CreateNew);
        await input.CopyToAsync(output, token).ConfigureAwait(false);
    }
}

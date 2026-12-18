using System.IO;

namespace AntennaLive.App;

internal static class StudioRestore
{
    internal const string Incoming = "incoming";
    private const string Previous = "previous";
    private const string Rollback = "rollback";
    private const string ReplacementSuffix = ".restore-replacement";

    internal static string PendingPath(string directory) => Path.Combine(directory, ".restore-pending");

    // Instance lock held. No studio service may have opened the database yet.
    internal static bool ApplyPending(string directory)
    {
        string pending = PendingPath(directory);
        if (!Directory.Exists(pending))
            return true;

        var incoming = Path.Combine(pending, Incoming);
        var previous = Path.Combine(pending, Previous);
        var rollback = Path.Combine(pending, Rollback);
        var completed = Path.Combine(directory, ".restore-previous");
        var files = new[]
        {
            StudioBackup.DatabaseName + "-wal", StudioBackup.DatabaseName + "-shm",
            StudioBackup.DatabaseName + "-journal", StudioBackup.DatabaseName, StationCharter.FileName
        }.Concat(Directory.EnumerateFiles(incoming, "*.png").Select(Path.GetFileName).OfType<string>())
            .ToArray();

        // Publish the full set of originals before touching any live file. An absent
        // file in this directory means it was absent in the original installation.
        if (!Directory.Exists(previous))
        {
            var preparing = previous + ".tmp";
            if (Directory.Exists(preparing))
                Directory.Delete(preparing, recursive: true);
            Directory.CreateDirectory(preparing);
            foreach (var name in files)
            {
                var live = Path.Combine(directory, name);
                if (File.Exists(live))
                    CopyFlushed(live, Path.Combine(preparing, name));
            }
            Directory.Move(preparing, previous);
        }

        if (Directory.Exists(completed))
            Directory.Delete(completed, recursive: true);

        if (!Directory.Exists(rollback))
        {
            try
            {
                Install(incoming, directory, files);
                Directory.Move(pending, completed);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Directory.CreateDirectory(rollback);
            }
        }

        Install(previous, directory, files);
        Directory.Move(pending, completed);
        return false;
    }

    private static void Install(string source, string destination, IEnumerable<string> files)
    {
        foreach (var name in files)
        {
            var original = Path.Combine(source, name);
            var live = Path.Combine(destination, name);
            var replacement = live + ReplacementSuffix;
            if (File.Exists(original))
            {
                CopyFlushed(original, replacement);
                File.Move(replacement, live, overwrite: true);
            }
            else
            {
                File.Delete(replacement);
                File.Delete(live);
            }
        }
    }

    private static void CopyFlushed(string source, string destination)
    {
        using var input = File.OpenRead(source);
        using var output = File.Create(destination);
        input.CopyTo(output);
        output.Flush(flushToDisk: true);
    }
}

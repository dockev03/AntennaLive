using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using AntennaLive.Audio;

namespace AntennaLive.App;

internal sealed partial class SupportArchive(string logDirectory)
{
    internal Task ExportAsync(string destination, OutputMode mode, bool fallback, RoutingMatrix routes,
        CancellationToken token) => Task.Run(async () =>
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $"{Guid.NewGuid():N}.part");
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
            {
                using var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
                await using (var configuration = archive.CreateEntry("configuration.json").Open())
                {
                    await JsonSerializer.SerializeAsync(configuration, new
                    {
                        Version = typeof(SupportArchive).Assembly.GetName().Version?.ToString(),
                        OutputMode = mode.ToString(),
                        IsFallback = fallback,
                        Routing = Enum.GetValues<PlayerId>().ToDictionary(id => id.ToString(), id => routes[id])
                    }, cancellationToken: token).ConfigureAwait(false);
                }

                foreach (string path in Directory.EnumerateFiles(logDirectory, "studio-*.log"))
                {
                    token.ThrowIfCancellationRequested();
                    string name = Path.GetFileName(path);
                    if (LogName().IsMatch(name))
                        await CopyLogAsync(archive, path, name, token).ConfigureAwait(false);
                }
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }, token);

    private static async Task CopyLogAsync(ZipArchive archive, string path, string name, CancellationToken token)
    {
        FileStream source;
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return;
            source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            return; // Rotation may remove a file after enumeration.
        }

        await using var opened = source;
        using var reader = new StreamReader(source, leaveOpen: true);
        await using var entry = archive.CreateEntry($"logs/{name}").Open();
        await using var writer = new StreamWriter(entry, leaveOpen: true);
        while (await reader.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            var prefix = LogPrefix().Match(line);
            // Webhook names are user input. Keep only single-line technical events.
            if (prefix.Success && !line.AsSpan(prefix.Length).StartsWith("Webhook «", StringComparison.Ordinal))
                await writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
        }
    }

    [GeneratedRegex(@"\Astudio-\d{8}(?:_\d+)?\.log\z", RegexOptions.CultureInvariant)]
    private static partial Regex LogName();

    [GeneratedRegex(@"\A\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[[A-Z]{3}\] ", RegexOptions.CultureInvariant)]
    private static partial Regex LogPrefix();
}

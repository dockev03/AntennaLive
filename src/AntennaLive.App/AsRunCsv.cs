using System.Globalization;
using System.IO;
using System.Text;
using AntennaLive.Data;

namespace AntennaLive.App;

internal static class AsRunCsv
{
    internal static async Task SaveAsync(string path, IReadOnlyList<AsRunEntry> entries, CancellationToken token)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, useAsync: true))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
            {
                writer.NewLine = "\r\n";
                await writer.WriteLineAsync("started_utc,source,media_id,rundown_id,rundown_item_id,title,artist".AsMemory(), token)
                    .ConfigureAwait(false);
                foreach (var entry in entries)
                {
                    string line = string.Join(',',
                        entry.StartedUtc.ToString("O", CultureInfo.InvariantCulture), entry.Source,
                        entry.MediaId?.ToString(CultureInfo.InvariantCulture), entry.RundownId?.ToString(CultureInfo.InvariantCulture),
                        entry.RundownItemId, Quote(entry.Title), Quote(entry.Artist));
                    await writer.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static string Quote(string? value)
    {
        value ??= "";
        var trimmed = value.AsSpan().TrimStart();
        if ((!trimmed.IsEmpty && trimmed[0] is '=' or '+' or '-' or '@') ||
            (value.Length > 0 && value[0] is '\t' or '\r' or '\n'))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}

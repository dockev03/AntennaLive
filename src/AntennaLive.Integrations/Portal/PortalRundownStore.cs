using System.Globalization;
using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

public sealed record StoredPortalRundowns(Uri Address, string? ETag, byte[] Body, PortalRundownDay Day);

/// <summary>Derniers conducteurs reçus, un fichier par jour : ils servent pendant une coupure, redémarrage compris.</summary>
public sealed class PortalRundownStore(string directory)
{
    private sealed record Envelope(Uri Address, string? ETag, byte[] Body);

    public async Task SaveAsync(StoredPortalRundowns day, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string path = PathOf(day.Day.Date);
        string temporary = path + ".tmp";
        await using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536,
            FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(file, new Envelope(day.Address, day.ETag, day.Body), cancellationToken: token)
                .ConfigureAwait(false);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Nul sans conducteur gardé ; <see cref="JsonException"/> s'il est illisible.</summary>
    public async Task<StoredPortalRundowns?> LoadAsync(DateOnly date, CancellationToken token)
    {
        string path = PathOf(date);
        if (!File.Exists(path))
            return null;
        var stored = JsonSerializer.Deserialize<Envelope>(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
        return stored is { Address: not null, Body: not null }
            ? new(stored.Address, stored.ETag, stored.Body, PortalRundownDay.Parse(stored.Body))
            : throw new JsonException("Conducteurs gardés illisibles.");
    }

    /// <summary>Oublie les jours que plus rien ne demande ; tous avec une liste vide.</summary>
    public void Keep(params DateOnly[] dates)
    {
        if (!Directory.Exists(directory))
            return;
        var keep = dates.Select(PathOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(directory, "rundowns-*"))
        {
            if (!keep.Contains(path))
                File.Delete(path);
        }
    }

    private string PathOf(DateOnly date) =>
        Path.Combine(directory, "rundowns-" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
}

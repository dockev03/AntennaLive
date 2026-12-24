using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

public sealed record StoredPortalPlan(Uri Address, string? ETag, DateTimeOffset ReceivedAt, byte[] Body, PortalPlan Plan);

/// <summary>Dernier plan reçu, gardé sur disque : il sert pendant une coupure, redémarrage compris.</summary>
public sealed class PortalPlanStore(string directory)
{
    private sealed record Envelope(Uri Address, string? ETag, DateTimeOffset ReceivedAt, byte[] Body);

    private readonly string path = Path.Combine(directory, "plan.json");

    public async Task SaveAsync(StoredPortalPlan plan, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string temporary = path + ".tmp";
        await using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536,
            FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(file, new Envelope(plan.Address, plan.ETag, plan.ReceivedAt, plan.Body),
                cancellationToken: token).ConfigureAwait(false);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Nul sans plan gardé ; <see cref="JsonException"/> s'il est illisible.</summary>
    public async Task<StoredPortalPlan?> LoadAsync(CancellationToken token)
    {
        if (!File.Exists(path))
            return null;
        var stored = JsonSerializer.Deserialize<Envelope>(await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
        return stored is { Address: not null, Body: not null }
            ? new(stored.Address, stored.ETag, stored.ReceivedAt, stored.Body, PortalPlan.Parse(stored.Body))
            : throw new JsonException("Plan gardé illisible.");
    }

    public void Delete() => File.Delete(path);
}

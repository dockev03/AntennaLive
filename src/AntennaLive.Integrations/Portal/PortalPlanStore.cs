using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

public sealed record StoredPortalPlan(Uri Address, string? ETag, DateTimeOffset ReceivedAt, byte[] Body, PortalPlan Plan);

/// <summary>Dernier plan reçu, gardé sur disque : il sert pendant une coupure, redémarrage compris.</summary>
public sealed record PortalScreenVersion(string Content, DateTimeOffset WindowEnd)
{
    /// <summary>Ce qui se joue d'un écran : heure, fenêtre, mode et sons. Le libellé n'en fait pas partie.</summary>
    public static PortalScreenVersion Of(PortalPlanItem item) =>
        new(JsonSerializer.Serialize(new { item.DueAt, item.WindowEnd, item.Mode, item.Media }), item.WindowEnd);
}

/// <summary>
/// Antenne vue du portail, gardée pour un redémarrage (POR-16) : prise, accusée par le portail, et confirmée par un plan lu
/// ensuite. <see cref="SeenAt"/> dit quand le studio tournait encore.
/// </summary>
public sealed record PortalAirRecord(bool Taken, bool Acknowledged, bool Confirmed, DateTimeOffset SeenAt);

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

    private readonly string screens = Path.Combine(directory, "screens.json");

    /// <summary>Versions des écrans posées au conducteur (POR-14) : un écran commencé garde la sienne après un redémarrage.</summary>
    public async Task SaveScreensAsync(IReadOnlyDictionary<Guid, PortalScreenVersion> versions, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string temporary = screens + ".tmp";
        await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(versions), token).ConfigureAwait(false);
        File.Move(temporary, screens, overwrite: true);
    }

    /// <summary>Vide sans fichier ; <see cref="JsonException"/> s'il est illisible.</summary>
    public async Task<Dictionary<Guid, PortalScreenVersion>> LoadScreensAsync(CancellationToken token) => File.Exists(screens)
        ? JsonSerializer.Deserialize<Dictionary<Guid, PortalScreenVersion>>(
            await File.ReadAllBytesAsync(screens, token).ConfigureAwait(false)) ?? []
        : [];

    private readonly string air = Path.Combine(directory, "air.json");

    public async Task SaveAirAsync(PortalAirRecord record, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string temporary = air + ".tmp";
        await using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(file, record, cancellationToken: token).ConfigureAwait(false);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, air, overwrite: true);
    }

    /// <summary>Nul sans fichier ; <see cref="JsonException"/> s'il est illisible.</summary>
    public async Task<PortalAirRecord?> LoadAirAsync(CancellationToken token) => File.Exists(air)
        ? JsonSerializer.Deserialize<PortalAirRecord>(await File.ReadAllBytesAsync(air, token).ConfigureAwait(false)) : null;

    public void Delete()
    {
        File.Delete(path);
        File.Delete(screens);
    }
}

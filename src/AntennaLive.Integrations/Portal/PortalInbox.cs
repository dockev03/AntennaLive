using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

public enum PortalChange { Added, Replaced, Withdrawn }

/// <summary>Changement de dernière minute (POR-13). Un avertissement seulement : le plan reste la source de ce qui se joue.</summary>
public sealed record PortalAlert(Guid Id, PortalChange Change, Guid PlanItemId, string Label, DateTimeOffset DueAt,
    DateTimeOffset WindowEnd, long Revision, DateTimeOffset? SeenAt);

public static class PortalInbox
{
    public const int Version = 1;
    private const string PlanChange = "plan_change";

    /// <summary>
    /// Lit la réponse de <c>GET /inbox</c>. Les <c>type</c> et <c>change</c> inconnus sont ignorés. Un message connu
    /// illisible refuse toute la liste (<see cref="JsonException"/>) : la précédente reste.
    /// </summary>
    public static PortalAlert[] Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.GetProperty("version").GetInt32() != Version)
                throw new JsonException("Version de messages inconnue.");
            var alerts = new List<PortalAlert>();
            foreach (var message in root.GetProperty("messages").EnumerateArray())
            {
                if (message.GetProperty("type").GetString() != PlanChange)
                    continue;
                PortalChange? change = message.GetProperty("change").GetString() switch
                {
                    "added" => PortalChange.Added,
                    "replaced" => PortalChange.Replaced,
                    "withdrawn" => PortalChange.Withdrawn,
                    _ => null
                };
                if (change is not { } known)
                    continue;
                var seen = message.GetProperty("seenAt");
                alerts.Add(new(message.GetProperty("id").GetGuid(), known, message.GetProperty("planItemId").GetGuid(),
                    message.GetProperty("label").GetString() ?? "", message.GetProperty("dueAt").GetDateTimeOffset(),
                    message.GetProperty("windowEnd").GetDateTimeOffset(), message.GetProperty("revision").GetInt64(),
                    seen.ValueKind == JsonValueKind.Null ? null : seen.GetDateTimeOffset()));
            }
            return [.. alerts];
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new JsonException("Messages illisibles.", error);
        }
    }
}

public sealed record StoredPortalInbox(Uri Address, string? ETag, byte[] Body);

/// <summary>Dernière liste reçue, gardée sur disque : elle reste affichée pendant une coupure, redémarrage compris.</summary>
public sealed class PortalInboxStore(string directory)
{
    private readonly string path = Path.Combine(directory, "inbox.json");

    public async Task SaveAsync(StoredPortalInbox inbox, CancellationToken token)
    {
        Directory.CreateDirectory(directory);
        string temporary = path + ".tmp";
        await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(inbox), token).ConfigureAwait(false);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Nul sans liste gardée ; <see cref="JsonException"/> si elle est illisible.</summary>
    public async Task<StoredPortalInbox?> LoadAsync(CancellationToken token)
    {
        if (!File.Exists(path))
            return null;
        var stored = JsonSerializer.Deserialize<StoredPortalInbox>(
            await File.ReadAllBytesAsync(path, token).ConfigureAwait(false));
        return stored is { Address: not null, Body: not null } ? stored : throw new JsonException("Messages gardés illisibles.");
    }
}

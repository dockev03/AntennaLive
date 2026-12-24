using System.Text.Json;

namespace AntennaLive.Integrations.Portal;

public enum PortalMode { Soft, Strict }

/// <summary>Son d'un élément du plan. <see cref="Id"/> désigne toujours le même fichier, <see cref="Sha256"/> le prouve.</summary>
public sealed record PortalMedia(Guid Id, int Position, string Role, string Title, string? Artist, TimeSpan Duration,
    string Sha256);

public sealed record PortalPlanItem(Guid Id, string Label, DateTimeOffset DueAt, DateTimeOffset WindowEnd, PortalMode Mode,
    bool Locked, IReadOnlyList<PortalMedia> Media);

public sealed record PortalPlan(long Revision, IReadOnlyList<PortalPlanItem> Items)
{
    public const int Version = 1;

    /// <summary>Sons distincts du plan : un jingle placé deux fois n'est copié qu'une fois.</summary>
    public IEnumerable<PortalMedia> DistinctMedia => Items.SelectMany(item => item.Media).DistinctBy(media => media.Id);

    /// <summary>
    /// Lit la réponse de <c>GET /plan</c> (contrat studio-v1). Seuls les écrans (<c>ad_break</c>) sont gardés : les autres
    /// <c>kind</c> et les champs inconnus sont ignorés. Un écran illisible refuse tout le plan (<see cref="JsonException"/>) :
    /// le plan précédent sert encore, plutôt qu'un plan amputé.
    /// </summary>
    public static PortalPlan Parse(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.GetProperty("version").GetInt32() != Version)
                throw new JsonException("Version de plan inconnue.");
            var items = new List<PortalPlanItem>();
            foreach (var item in root.GetProperty("items").EnumerateArray())
            {
                if (item.GetProperty("kind").GetString() != "ad_break")
                    continue;
                var media = item.GetProperty("media").EnumerateArray().Select(ParseMedia).OrderBy(m => m.Position).ToArray();
                items.Add(new(item.GetProperty("id").GetGuid(), item.GetProperty("label").GetString() ?? "",
                    item.GetProperty("dueAt").GetDateTimeOffset(), item.GetProperty("windowEnd").GetDateTimeOffset(),
                    item.GetProperty("mode").GetString() == "strict" ? PortalMode.Strict : PortalMode.Soft,
                    item.GetProperty("locked").GetBoolean(), media));
            }
            return new(root.GetProperty("revision").GetInt64(), items);
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new JsonException("Plan illisible.", error);
        }
    }

    private static PortalMedia ParseMedia(JsonElement media)
    {
        string sha256 = media.GetProperty("sha256").GetString() ?? "";
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
            throw new JsonException("Empreinte illisible.");
        return new(media.GetProperty("id").GetGuid(), media.GetProperty("position").GetInt32(),
            media.GetProperty("role").GetString() ?? "", media.GetProperty("title").GetString() ?? "",
            media.GetProperty("artist").GetString(),
            TimeSpan.FromMilliseconds(media.GetProperty("durationMs").GetInt32()), sha256.ToLowerInvariant());
    }
}

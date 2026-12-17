using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntennaLive.Integrations.Webhooks;

/// <summary>
/// Corps des webhooks : `{{event}}`, `{{title}}`, `{{artist}}` et `{{time}}` (ISO 8601 UTC). Les valeurs sont
/// échappées pour être placées dans une chaîne JSON ; un texte inconnu entre accolades reste tel quel.
/// </summary>
public static partial class WebhookTemplate
{
    public static readonly IReadOnlyList<string> Placeholders = ["event", "title", "artist", "time"];

    public static string Render(string template, WebhookPayload payload)
    {
        var values = new Dictionary<string, string>
        {
            ["event"] = WebhookRules.Code(payload.Event),
            ["title"] = payload.Title,
            ["artist"] = payload.Artist,
            ["time"] = payload.Time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)
        };
        // Une seule passe : une valeur qui contient « {{artist}} » n'est jamais réinterprétée.
        return Token().Replace(template, match =>
            JsonEncodedText.Encode(values[match.Groups[1].Value], JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString());
    }

    [GeneratedRegex(@"\{\{(event|title|artist|time)\}\}")]
    private static partial Regex Token();
}

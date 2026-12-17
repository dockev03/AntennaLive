using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AntennaLive.App;

/// <summary>
/// Charte de la station (PER-03) : nom, logo et couleur d'accent. <paramref name="LogoPath"/> est un chemin absolu vers un PNG
/// déjà vérifié, <paramref name="AccentHex"/> un <c>#RRGGBB</c> en majuscules et assez clair pour le thème sombre.
/// </summary>
public sealed record StationIdentity(string Name, string? LogoPath, string? AccentHex)
{
    public static StationIdentity Default(string name) => new(name, null, null);
}

/// <summary>Résultat de la lecture de la charte : l'identité retenue et les champs ignorés (noms de champ, jamais de valeur).</summary>
public sealed record CharterLoad(StationIdentity Identity, IReadOnlyList<string> Ignored);

/// <summary>
/// Lit <c>station.json</c> dans le dossier de données. Fichier absent : identité par défaut. Champ invalide : ignoré et signalé,
/// les autres champs restent pris en compte. Aucun nom de radio n'est codé en dur : le nom par défaut est celui du logiciel.
/// </summary>
public static partial class StationCharter
{
    public const string FileName = "station.json";
    public const int MaxNameLength = 40;
    public const long MaxLogoBytes = 2 * 1024 * 1024;

    /// <summary>Luminance relative minimale de l'accent : il sert de fond aux boutons principaux, texte sombre dessus.</summary>
    public const double MinimumAccentLuminance = 0.2;

    private sealed record CharterDto(string? Name, string? Logo, string? Accent);

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();

    public static async Task<CharterLoad> LoadAsync(string directory, string defaultName, CancellationToken token)
    {
        var fallback = StationIdentity.Default(defaultName);
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
            return new CharterLoad(fallback, []);

        CharterDto? dto;
        try
        {
            await using var stream = File.OpenRead(path);
            dto = await JsonSerializer.DeserializeAsync<CharterDto>(stream, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }, token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new CharterLoad(fallback, [FileName]);
        }
        if (dto is null)
            return new CharterLoad(fallback, [FileName]);

        var ignored = new List<string>();
        string? name = dto.Name?.Trim();
        if (name is null)
            name = defaultName;
        else if (name.Length is 0 or > MaxNameLength || name.Any(char.IsControl))
        {
            ignored.Add(nameof(CharterDto.Name));
            name = defaultName;
        }

        string? logo = null;
        if (dto.Logo is { } file)
        {
            logo = ResolveLogo(directory, file);
            if (logo is null)
                ignored.Add(nameof(CharterDto.Logo));
        }

        string? accent = null;
        if (dto.Accent is { } hex)
        {
            accent = NormalizeAccent(hex);
            if (accent is null)
                ignored.Add(nameof(CharterDto.Accent));
        }
        return new CharterLoad(new StationIdentity(name, logo, accent), ignored);
    }

    /// <summary>Le logo est un PNG nommé dans le dossier de données : ni sous-dossier ni chemin remontant.</summary>
    private static string? ResolveLogo(string directory, string file)
    {
        if (file.Length == 0 || Path.GetFileName(file) != file || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            return null;
        var info = new FileInfo(Path.Combine(directory, file));
        return info.Exists && info.Length is > 0 and <= MaxLogoBytes ? info.FullName : null;
    }

    internal static string? NormalizeAccent(string hex)
    {
        if (!HexColor().IsMatch(hex))
            return null;
        return Luminance(hex) >= MinimumAccentLuminance ? hex.ToUpperInvariant() : null;
    }

    /// <summary>Luminance relative WCAG d'un <c>#RRGGBB</c>.</summary>
    internal static double Luminance(string hex)
    {
        static double Channel(string part)
        {
            double value = Convert.ToInt32(part, 16) / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(hex[1..3]) + 0.7152 * Channel(hex[3..5]) + 0.0722 * Channel(hex[5..7]);
    }
}

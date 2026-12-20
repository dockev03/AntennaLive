using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

public enum AppTheme
{
    Dark,
    Light,
    HighContrast
}

/// <summary>Apparence de l'interface (PER-04) : thème et taille de police, pris en compte au démarrage suivant.</summary>
public sealed record Appearance(AppTheme Theme, int FontPercent)
{
    /// <summary>Échelles de police proposées, en pourcentage de la taille du thème.</summary>
    public static IReadOnlyList<int> FontPercents { get; } = [90, 100, 110, 120, 130];

    public static Appearance Default { get; } = new(AppTheme.Dark, 100);

    public bool IsValid => Enum.IsDefined(Theme) && FontPercents.Contains(FontPercent);

    public double FontScale => FontPercent / 100.0;
}

/// <summary>Réglage local <c>appearance.v1</c>. Illisible ou absent : thème sombre, police à 100 %.</summary>
public sealed class AppearancePreferences(SettingRepository settings)
{
    internal const string Key = "appearance.v1";

    private sealed record AppearanceDto(int Version, string? Theme, int FontPercent);

    public Appearance Current { get; private set; } = Appearance.Default;

    /// <summary>Faux si la valeur enregistrée est illisible ou hors bornes : les défauts sont alors retenus.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        Current = Appearance.Default;
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json is null)
            return true;
        try
        {
            var dto = JsonSerializer.Deserialize<AppearanceDto>(json);
            if (dto is not { Version: 1 } || !Enum.TryParse(dto.Theme, out AppTheme theme))
                return false;
            var appearance = new Appearance(theme, dto.FontPercent);
            if (!appearance.IsValid)
                return false;
            Current = appearance;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SaveAsync(Appearance appearance, CancellationToken token)
    {
        if (!appearance.IsValid)
            throw new ArgumentException("Apparence invalide.", nameof(appearance));
        await settings.SetAsync(Key, JsonSerializer.Serialize(
            new AppearanceDto(1, appearance.Theme.ToString(), appearance.FontPercent)), token).ConfigureAwait(false);
        Current = appearance;
    }
}

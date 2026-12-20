using System.Globalization;
using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Langue de l'interface (PER-09). Le français est la langue d'origine des textes, l'anglais une traduction complète.</summary>
public enum UiLanguage
{
    French,
    English
}

public static class UiLanguages
{
    public static IReadOnlyList<UiLanguage> All { get; } = [UiLanguage.French, UiLanguage.English];

    /// <summary>Culture d'interface de la langue : <c>fr</c> lit les <c>.resx</c> d'origine, <c>en</c> les <c>.en.resx</c>.</summary>
    public static CultureInfo Culture(UiLanguage language) => CultureInfo.GetCultureInfo(language == UiLanguage.English ? "en" : "fr");

    /// <summary>Fixe la langue des textes de toute l'application. Seule la culture d'interface change : formats de dates et de nombres restent ceux de Windows.</summary>
    public static void Apply(UiLanguage language)
    {
        var culture = Culture(language);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}

/// <summary>Réglage local <c>language.v1</c>, lu avant la première fenêtre : un changement ne joue qu'au démarrage suivant (ADR-55, ADR-57). Illisible : français.</summary>
public sealed class LanguagePreferences(SettingRepository settings)
{
    internal const string Key = "language.v1";

    private sealed record LanguageDto(int Version, string? Language);

    public UiLanguage Current { get; private set; } = UiLanguage.French;

    /// <summary>Faux si la valeur enregistrée est illisible ou inconnue : le français est alors retenu.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        Current = UiLanguage.French;
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json is null)
            return true;
        try
        {
            var dto = JsonSerializer.Deserialize<LanguageDto>(json);
            if (dto is not { Version: 1 } || !Enum.TryParse(dto.Language, out UiLanguage language) || !Enum.IsDefined(language))
                return false;
            Current = language;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SaveAsync(UiLanguage language, CancellationToken token)
    {
        if (!Enum.IsDefined(language))
            throw new ArgumentException("Langue inconnue.", nameof(language));
        await settings.SetAsync(Key, JsonSerializer.Serialize(new LanguageDto(1, language.ToString())), token).ConfigureAwait(false);
        Current = language;
    }
}

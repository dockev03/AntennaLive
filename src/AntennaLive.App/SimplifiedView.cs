using System.Text.Json;
using System.Windows;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Mode simplifié (PER-10, ADR-57) : replie les contrôles marqués <c>local:SimplifiedView.IsAdvanced="True"</c> (configuration, outils,
/// édition fine des médias). Lu au démarrage, avant la première fenêtre : un changement ne joue qu'au démarrage suivant, comme
/// l'apparence (ADR-55). L'antenne n'est jamais concernée : lancer, arrêter, la panique, charger et changer de page ne portent pas ce marquage.
/// </summary>
public static class SimplifiedView
{
    /// <summary>Vrai si le mode simplifié est actif pour cette exécution. Faux dans les tests de fenêtres.</summary>
    public static bool Enabled { get; internal set; }

    public static readonly DependencyProperty IsAdvancedProperty = DependencyProperty.RegisterAttached(
        "IsAdvanced", typeof(bool), typeof(SimplifiedView), new PropertyMetadata(false, OnAdvancedChanged));

    public static bool GetIsAdvanced(DependencyObject element) => (bool)element.GetValue(IsAdvancedProperty);

    public static void SetIsAdvanced(DependencyObject element, bool value) => element.SetValue(IsAdvancedProperty, value);

    /// <summary>Visibilité voulue par le code d'un contrôle avancé : replié en mode simplifié, quel que soit le besoin.</summary>
    internal static Visibility Resolve(bool wanted, DependencyObject? element = null) =>
        wanted && !(Enabled && element is not null && GetIsAdvanced(element)) ? Visibility.Visible : Visibility.Collapsed;

    private static void OnAdvancedChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (Enabled && e.NewValue is true && element is UIElement ui)
            ui.Visibility = Visibility.Collapsed;
    }
}

/// <summary>Réglage local <c>simplified.v1</c>. Absent ou illisible : mode complet.</summary>
public sealed class SimplifiedPreferences(SettingRepository settings)
{
    internal const string Key = "simplified.v1";

    private sealed record SimplifiedDto(int Version, bool Enabled);

    public bool Enabled { get; private set; }

    /// <summary>Faux si la valeur enregistrée est illisible : le mode complet est alors retenu.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        Enabled = false;
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json is null)
            return true;
        try
        {
            var dto = JsonSerializer.Deserialize<SimplifiedDto>(json);
            if (dto is not { Version: 1 })
                return false;
            Enabled = dto.Enabled;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SaveAsync(bool enabled, CancellationToken token)
    {
        await settings.SetAsync(Key, JsonSerializer.Serialize(new SimplifiedDto(1, enabled)), token).ConfigureAwait(false);
        Enabled = enabled;
    }
}

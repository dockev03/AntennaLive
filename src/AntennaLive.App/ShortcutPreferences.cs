using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Raccourcis clavier enregistrés (PER-07), réglage local <c>shortcuts.v1</c> : objet JSON identifiant vers touche,
/// texte vide pour une touche par défaut retirée. Une entrée illisible, réservée ou en double est ignorée (la touche par
/// défaut reste) et <see cref="LoadAsync"/> répond faux ; les autres entrées restent prises en compte.
/// </summary>
internal sealed class ShortcutPreferences(SettingRepository settings)
{
    internal const string Key = "shortcuts.v1";

    public ShortcutMap Map { get; } = new();

    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json is null)
            return true;
        Dictionary<string, string>? stored;
        try
        {
            stored = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        }
        catch (JsonException)
        {
            return false;
        }
        if (stored is null)
            return false;

        // Deux passes : les retraits et changements libèrent des touches avant d'attribuer, quel que soit l'ordre du fichier.
        bool valid = true;
        var wanted = new Dictionary<string, ShortcutChord?>();
        foreach (var (id, text) in stored)
        {
            if (ShortcutCatalog.Find(id) is null)
            {
                valid = false;
                continue;
            }
            if (string.IsNullOrEmpty(text))
                wanted[id] = null;
            else if (ShortcutChord.TryParse(text, out var chord) && !chord.IsReserved)
                wanted[id] = chord;
            else
                valid = false;
        }
        foreach (var id in wanted.Keys)
            Map.TryAssign(id, null, out _);
        // Touche par défaut arrivée après le réglage enregistré (POR-15) : le choix de l'utilisateur la garde.
        if (!wanted.ContainsKey(ShortcutCatalog.PortalMarker) &&
            wanted.ContainsValue(ShortcutCatalog.Defaults[ShortcutCatalog.PortalMarker]))
            Map.TryAssign(ShortcutCatalog.PortalMarker, null, out _);
        foreach (var (id, chord) in wanted)
        {
            if (chord is not { } value)
                continue;
            if (Map.TryAssign(id, value, out _) == ShortcutAssign.Done)
                continue;
            // Entrée refusée : l'action retrouve sa touche par défaut si elle est libre.
            valid = false;
            if (ShortcutCatalog.Defaults.TryGetValue(id, out var standard))
                Map.TryAssign(id, standard, out _);
        }
        return valid;
    }

    public async Task SaveAsync(CancellationToken token)
    {
        var snapshot = Map.Snapshot();
        var stored = new Dictionary<string, string>();
        foreach (var action in ShortcutCatalog.All)
        {
            bool has = snapshot.TryGetValue(action.Id, out var chord);
            bool isDefault = ShortcutCatalog.Defaults.TryGetValue(action.Id, out var standard);
            if (has && isDefault && chord == standard)
                continue;
            if (!has && !isDefault)
                continue;
            stored[action.Id] = has ? chord.ToString() : "";
        }
        await settings.SetAsync(Key, JsonSerializer.Serialize(stored), token).ConfigureAwait(false);
    }
}

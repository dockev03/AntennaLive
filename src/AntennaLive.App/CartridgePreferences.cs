using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Réglage local du cartoucheur (CAR-01) : nombre de cartouches affichées, de 4 à 8, 6 par défaut.</summary>
public sealed class CartridgePreferences(SettingRepository settings)
{
    public const int MinCount = 4;
    public const int MaxCount = CartridgeRepository.MaxSlots;
    public const int DefaultCount = 6;
    internal const string Key = "cartridge.count.v1";

    private int count = DefaultCount;

    public int Count => Volatile.Read(ref count);

    /// <summary>Faux si la valeur enregistrée est illisible ou hors bornes : la valeur par défaut reste alors en vigueur.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            int value = JsonSerializer.Deserialize<int>(json);
            if (value is < MinCount or > MaxCount)
                return false;
            Volatile.Write(ref count, value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal const string AlertsKey = "cartridge.endAlerts.v1";

    private object alerts = CartridgeAlertSettings.Default; // encadré : Volatile exige un type référence

    internal CartridgeAlertSettings Alerts => (CartridgeAlertSettings)Volatile.Read(ref alerts);

    /// <summary>Faux si le réglage enregistré est illisible ou invalide : les seuils par défaut restent alors en vigueur.</summary>
    internal async Task<bool> LoadAlertsAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(AlertsKey, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            var stored = JsonSerializer.Deserialize<CartridgeAlertSettings>(json);
            if (!stored.IsValid)
                return false;
            Volatile.Write(ref alerts, stored);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal async Task SaveAlertsAsync(CartridgeAlertSettings value, CancellationToken token)
    {
        if (!value.IsValid)
            throw new ArgumentOutOfRangeException(nameof(value));
        await settings.SetAsync(AlertsKey, JsonSerializer.Serialize(value), token).ConfigureAwait(false);
        Volatile.Write(ref alerts, value);
    }

    public async Task SaveAsync(int value, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, MinCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, MaxCount);
        await settings.SetAsync(Key, JsonSerializer.Serialize(value), token).ConfigureAwait(false);
        Volatile.Write(ref count, value);
    }
}

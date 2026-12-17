using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Cartes du mixage interne (AUD-10), propres à ce poste : identifiant Windows, et nom pour les reconnaître si elles manquent.</summary>
public sealed class MixDevicePreferences(SettingRepository settings, StudioOutput output)
{
    internal const string Key = "audio.mix.devices.v1";

    /// <summary>Faux si le réglage est illisible ou désigne deux fois la même sortie : aucun casque n'est alors ouvert.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            if (JsonSerializer.Deserialize<MixDevices>(json) is not { IsValid: true } devices ||
                new[] { devices.Program, devices.Headphones, devices.Backup }.Any(device => device is not null && !IsComplete(device)))
                return false;
            await output.SelectDevicesAsync(devices, token).ConfigureAwait(false);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SaveAsync(MixDevices devices, CancellationToken token)
    {
        if (!devices.IsValid)
            throw new ArgumentException("Program, headphones and backup must be distinct devices.", nameof(devices));
        await settings.SetAsync(Key, JsonSerializer.Serialize(devices), token).ConfigureAwait(false);
        await output.SelectDevicesAsync(devices, token).ConfigureAwait(false);
    }

    private static bool IsComplete(AudioDevice device) =>
        !string.IsNullOrWhiteSpace(device.Id) && device.Name is not null && device.Adapter is not null;
}

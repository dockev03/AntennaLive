using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Data;

namespace AntennaLive.App;

public sealed class FadePreferences(SettingRepository settings, StudioPlayers players)
{
    internal const string Key = "audio.fades.v1";
    private static readonly JsonSerializerOptions Options = new() { RespectRequiredConstructorParameters = true };

    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            var fades = JsonSerializer.Deserialize<FadeSettings>(json, Options);
            if (fades == null)
                return false;
            players.DefaultFades = fades;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    public async Task SaveAsync(FadeSettings fades, CancellationToken token)
    {
        await settings.SetAsync(Key, JsonSerializer.Serialize(fades), token).ConfigureAwait(false);
        players.DefaultFades = fades;
    }
}

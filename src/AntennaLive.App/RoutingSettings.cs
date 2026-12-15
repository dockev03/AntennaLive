using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Data;

namespace AntennaLive.App;

public sealed class RoutingSettings(SettingRepository settings, StudioPlayers players)
{
    internal const string Key = "audio.xusb.leftChannels.v1";

    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json == null)
            return true;

        try
        {
            players.Routing = new RoutingMatrix(JsonSerializer.Deserialize<int[]>(json));
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return false;
        }
    }

    public async Task SaveAsync(RoutingMatrix matrix, CancellationToken token)
    {
        await settings.SetAsync(Key, JsonSerializer.Serialize(matrix.ToArray()), token).ConfigureAwait(false);
        players.Routing = matrix;
    }
}

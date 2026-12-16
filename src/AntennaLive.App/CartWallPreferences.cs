using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Réglages locaux du cart wall (CW-05) : durée du fondu à l'arrêt, en millisecondes.</summary>
public sealed class CartWallPreferences(SettingRepository settings)
{
    public const int DefaultStopFadeMilliseconds = 300;
    public const int MaxStopFadeMilliseconds = 5000;
    internal const string Key = "cartwall.stopfade.v1";

    private int stopFadeMilliseconds = DefaultStopFadeMilliseconds;

    public int StopFadeMilliseconds => Volatile.Read(ref stopFadeMilliseconds);
    public TimeSpan StopFade => TimeSpan.FromMilliseconds(StopFadeMilliseconds);

    /// <summary>Faux si la valeur enregistrée est illisible ou hors bornes : la valeur par défaut reste alors en vigueur.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            int value = JsonSerializer.Deserialize<int>(json);
            if (value is < 0 or > MaxStopFadeMilliseconds)
                return false;
            Volatile.Write(ref stopFadeMilliseconds, value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SaveAsync(int milliseconds, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(milliseconds, MaxStopFadeMilliseconds);
        await settings.SetAsync(Key, JsonSerializer.Serialize(milliseconds), token).ConfigureAwait(false);
        Volatile.Write(ref stopFadeMilliseconds, milliseconds);
    }
}

using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Réglages locaux du cart wall : durée du fondu à l'arrêt, en millisecondes (CW-05), et profil animateur ouvert (CW-09).
/// </summary>
public sealed class CartWallPreferences(SettingRepository settings)
{
    public const int DefaultStopFadeMilliseconds = 300;
    public const int MaxStopFadeMilliseconds = 5000;
    internal const string Key = "cartwall.stopfade.v1";
    internal const string ProfileKey = "cartwall.profile.v1";

    private int stopFadeMilliseconds = DefaultStopFadeMilliseconds;
    private long profileId;

    public int StopFadeMilliseconds => Volatile.Read(ref stopFadeMilliseconds);
    public TimeSpan StopFade => TimeSpan.FromMilliseconds(StopFadeMilliseconds);

    /// <summary>Profil animateur ouvert au dernier usage, 0 s'il n'y en a pas (le premier profil s'ouvre alors).</summary>
    public long ProfileId => Volatile.Read(ref profileId);

    /// <summary>Faux si une valeur enregistrée est illisible ou hors bornes : la valeur par défaut reste alors en vigueur.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        bool fade = await LoadStopFadeAsync(token).ConfigureAwait(false);
        bool profile = await LoadProfileAsync(token).ConfigureAwait(false);
        return fade && profile;
    }

    private async Task<bool> LoadStopFadeAsync(CancellationToken token)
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

    private async Task<bool> LoadProfileAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(ProfileKey, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            long value = JsonSerializer.Deserialize<long>(json);
            if (value < 0)
                return false;
            Volatile.Write(ref profileId, value);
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

    public async Task SaveProfileAsync(long id, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(id);
        await settings.SetAsync(ProfileKey, JsonSerializer.Serialize(id), token).ConfigureAwait(false);
        Volatile.Write(ref profileId, id);
    }
}

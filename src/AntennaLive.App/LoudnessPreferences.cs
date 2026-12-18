using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Normalisation à la lecture (MED-10) et seuil des silences de bord (MED-09).</summary>
public sealed class LoudnessPreferences(SettingRepository settings, StudioPlayers players, MediaRepository media)
{
    internal const string Key = "audio.loudness.v1";
    private static readonly JsonSerializerOptions Options = new() { RespectRequiredConstructorParameters = true };
    private LoudnessSettings current = LoudnessSettings.Default;

    public LoudnessSettings Current => Volatile.Read(ref current);

    /// <summary>Faux si la valeur enregistrée est illisible : les réglages par défaut restent appliqués.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json == null)
        {
            Apply(LoudnessSettings.Default);
            return true;
        }
        try
        {
            var value = JsonSerializer.Deserialize<LoudnessSettings>(json, Options);
            if (value is not { IsValid: true })
                return false;
            Apply(value);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Applique aux fichiers ouverts ensuite. Un nouveau seuil de silence relance l'analyse de la médiathèque.
    /// </summary>
    public async Task SaveAsync(LoudnessSettings value, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.IsValid)
            throw new ArgumentOutOfRangeException(nameof(value));
        bool reanalyze = value.SilenceThresholdDb != Current.SilenceThresholdDb;
        await settings.SetAsync(Key, JsonSerializer.Serialize(value), token).ConfigureAwait(false);
        Apply(value);
        if (reanalyze)
            await media.ReanalyzeAllAsync(token).ConfigureAwait(false);
    }

    private void Apply(LoudnessSettings value)
    {
        Volatile.Write(ref current, value);
        players.Loudness = value;
    }
}

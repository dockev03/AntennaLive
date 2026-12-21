using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Traitement par catégorie (AUD-14) et atténuation par jingle (CW-13). Le traitement est résolu à l'ouverture de
/// chaque fichier, hors du rendu : un changement vaut pour les fichiers ouverts ensuite.
/// </summary>
public sealed class ProcessingPreferences(SettingRepository settings, CategoryRepository categories,
    StudioPlayers players) : ITrackProcessingSource
{
    internal const string ProcessingKey = "audio.processing.v1";
    internal const string DuckKey = "cartwall.duck.v1";
    private static readonly JsonSerializerOptions Options = new() { RespectRequiredConstructorParameters = true };

    private ProcessingSettings processing = ProcessingSettings.Default;

    public ProcessingSettings Processing => Volatile.Read(ref processing);

    public DuckSettings Duck => players.Duck;

    /// <summary>Faux si une valeur enregistrée est illisible : les réglages par défaut restent appliqués.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        players.ProcessingSource = this;
        bool valid = true;
        if (await settings.GetAsync(ProcessingKey, token).ConfigureAwait(false) is { } json)
        {
            if (Read<ProcessingSettings>(json) is { IsValid: true } saved)
                Volatile.Write(ref processing, saved);
            else
                valid = false;
        }
        if (await settings.GetAsync(DuckKey, token).ConfigureAwait(false) is { } duckJson)
        {
            if (Read<DuckSettings>(duckJson) is { IsValid: true } duck)
                players.Duck = duck;
            else
                valid = false;
        }
        return valid;
    }

    private static T? Read<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task SaveAsync(ProcessingSettings value, DuckSettings duck, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(duck);
        if (!value.IsValid || !duck.IsValid)
            throw new ArgumentOutOfRangeException(nameof(value));
        await settings.SetAsync(ProcessingKey, JsonSerializer.Serialize(value), token).ConfigureAwait(false);
        await settings.SetAsync(DuckKey, JsonSerializer.Serialize(duck), token).ConfigureAwait(false);
        Volatile.Write(ref processing, value);
        players.Duck = duck;
    }

    /// <summary>Appelé à l'ouverture d'un fichier : une panne de la base laisse le titre partir sans traitement.</summary>
    public async ValueTask<ProcessingParameters?> ResolveAsync(long mediaId, CancellationToken token)
    {
        var current = Processing;
        if (!current.Enabled)
            return null;
        try
        {
            var profile = await categories.ResolveMediaProcessingAsync(mediaId, token).ConfigureAwait(false);
            return current.For(profile);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Traitement par catégorie : profil illisible, titre lu sans traitement ({ErrorType})", ex.GetType().Name);
            return null;
        }
    }
}

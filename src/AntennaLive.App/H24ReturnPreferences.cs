using System.Text.Json;
using AntennaLive.Audio;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>
/// Retour H24 (AZC-12, ADR-48). <see cref="Stream"/> : flux public saisi dans AntennaLive, null = fonction coupée.
/// <see cref="Channel"/> : tranche X32 d'écoute studio dont le fader lance le retour, null = PFL seul.
/// <see cref="Pair"/> : voie gauche de la paire X-USB qui alimente cette tranche.
/// </summary>
public sealed record H24ReturnSettings(Uri? Stream = null, int? Channel = null, int Pair = H24ReturnSettings.DefaultPair)
{
    public const int DefaultPair = 29;

    public bool IsConfigured => Stream is not null;

    /// <summary>Adresse http ou https complète, sans identifiants : elle apparaît dans le journal et à l'écran.</summary>
    public static bool IsStream(Uri? stream) =>
        stream is { IsAbsoluteUri: true, Scheme: "http" or "https", UserInfo.Length: 0 } && stream.Host.Length > 0;

    public bool IsValid => (Stream is null || IsStream(Stream)) &&
        Channel is null or (>= 1 and <= X32ChannelMap.ChannelCount) && Pair is >= 1 and < RoutingMatrix.ChannelCount && Pair % 2 == 1;
}

/// <summary>Contrôles de cohérence avec les tranches des lecteurs, les micros et le routage des lecteurs.</summary>
public enum H24ReturnConflict { None, Invalid, PlayerChannel, MicrophoneChannel, PlayerPair }

public static class H24ReturnRules
{
    public static H24ReturnConflict Check(H24ReturnSettings settings, X32ChannelMap channels, IReadOnlyList<int> microphones,
        RoutingMatrix routes)
    {
        if (!settings.IsValid)
            return H24ReturnConflict.Invalid;
        if (settings.Channel is { } channel)
        {
            if (channels.PlayerOf(channel) is not null)
                return H24ReturnConflict.PlayerChannel;
            if (microphones.Contains(channel))
                return H24ReturnConflict.MicrophoneChannel;
        }
        return H24Return.IsFreePair(routes, settings.Pair) ? H24ReturnConflict.None : H24ReturnConflict.PlayerPair;
    }
}

public sealed class H24ReturnPreferences(SettingRepository settings)
{
    internal const string Key = "h24return.v1";
    private sealed record Stored(string? Stream, int? Channel, int Pair);

    private H24ReturnSettings current = new();

    public H24ReturnSettings Current => Volatile.Read(ref current);

    public event Action? Changed;

    /// <summary>Faux si le réglage enregistré est illisible ou invalide : le retour reste coupé.</summary>
    public async Task<bool> LoadAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(Key, token).ConfigureAwait(false);
        if (json is null)
            return true;
        try
        {
            if (JsonSerializer.Deserialize<Stored>(json) is not { } stored)
                return false;
            Uri? stream = null;
            if (stored.Stream is not null && !Uri.TryCreate(stored.Stream, UriKind.Absolute, out stream))
                return false;
            var loaded = new H24ReturnSettings(stream, stored.Channel, stored.Pair);
            if (!loaded.IsValid)
                return false;
            Volatile.Write(ref current, loaded);
            Changed?.Invoke();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task SaveAsync(H24ReturnSettings value, CancellationToken token)
    {
        if (!value.IsValid)
            throw new ArgumentException("Invalid H24 return settings.", nameof(value));
        await settings.SetAsync(Key, JsonSerializer.Serialize(new Stored(value.Stream?.AbsoluteUri, value.Channel, value.Pair)), token)
            .ConfigureAwait(false);
        Volatile.Write(ref current, value);
        Changed?.Invoke();
    }
}

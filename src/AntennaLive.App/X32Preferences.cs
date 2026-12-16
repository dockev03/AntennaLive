using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Réglages locaux de la X32 (X32-01, X32-03). Par défaut l'intégration est coupée.</summary>
public sealed class X32Preferences(SettingRepository settings)
{
    internal const string ConnectionKey = "x32.connection.v1";
    internal const string ChannelsKey = "x32.channels.v1";
    public const int MinThreshold = 1;
    public const int MaxThreshold = 95;
    public const int DefaultThreshold = 5;

    private sealed record StoredConnection(bool Enabled, string? Address);
    private sealed record StoredChannels(int?[]? Channels, int ThresholdPercent);
    private sealed record Connection(bool Enabled, IPAddress? Address);
    private sealed record Faders(X32ChannelMap Channels, int ThresholdPercent);

    private Connection connection = new(false, null);
    private Faders faders = new(X32ChannelMap.Default, DefaultThreshold);

    public bool Enabled => Volatile.Read(ref connection).Enabled;

    /// <summary>Null : la console est recherchée sur le réseau.</summary>
    public IPAddress? Address => Volatile.Read(ref connection).Address;

    public X32ChannelMap Channels => Volatile.Read(ref faders).Channels;

    /// <summary>Position du fader, en pourcentage de sa course, au-delà de laquelle il est considéré comme levé (utilisé en 06b).</summary>
    public int ThresholdPercent => Volatile.Read(ref faders).ThresholdPercent;

    /// <summary>Levé après l'enregistrement de l'activation ou de l'adresse.</summary>
    public event Action? ConnectionChanged;

    /// <summary>Faux si le réglage enregistré est illisible ou invalide : la valeur en vigueur est conservée.</summary>
    public async Task<bool> LoadConnectionAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(ConnectionKey, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            if (JsonSerializer.Deserialize<StoredConnection>(json) is not { } stored || !TryParseAddress(stored.Address, out var address))
                return false;
            Volatile.Write(ref connection, new Connection(stored.Enabled, address));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Faux si le réglage enregistré est illisible ou invalide : la valeur en vigueur est conservée.</summary>
    public async Task<bool> LoadChannelsAsync(CancellationToken token)
    {
        var json = await settings.GetAsync(ChannelsKey, token).ConfigureAwait(false);
        if (json == null)
            return true;
        try
        {
            if (JsonSerializer.Deserialize<StoredChannels>(json) is not
                { Channels: { } channels, ThresholdPercent: >= MinThreshold and <= MaxThreshold } stored)
                return false;
            Volatile.Write(ref faders, new Faders(new X32ChannelMap(channels), stored.ThresholdPercent));
            return true;
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            return false;
        }
    }

    public async Task SaveConnectionAsync(bool enabled, IPAddress? address, CancellationToken token)
    {
        if (!TryParseAddress(address?.ToString(), out _))
            throw new ArgumentException("Expected an IPv4 unicast address.", nameof(address));
        await settings.SetAsync(ConnectionKey, JsonSerializer.Serialize(new StoredConnection(enabled, address?.ToString())), token)
            .ConfigureAwait(false);
        Volatile.Write(ref connection, new Connection(enabled, address));
        ConnectionChanged?.Invoke();
    }

    public async Task SaveChannelsAsync(X32ChannelMap channels, int thresholdPercent, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(thresholdPercent, MinThreshold);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(thresholdPercent, MaxThreshold);
        await settings.SetAsync(ChannelsKey, JsonSerializer.Serialize(new StoredChannels(channels.ToArray(), thresholdPercent)), token)
            .ConfigureAwait(false);
        Volatile.Write(ref faders, new Faders(channels, thresholdPercent));
    }

    /// <summary>Vrai pour un texte vide (recherche automatique, adresse nulle) ou une IPv4 complète d'un seul équipement.</summary>
    public static bool TryParseAddress(string? text, out IPAddress? address)
    {
        address = null;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return true;
        // La comparaison écarte les écritures abrégées ou octales, comme « 10.1 » ou « 192.168.01.5 ».
        if (!IPAddress.TryParse(text, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork ||
            parsed.ToString() != text || parsed.GetAddressBytes()[0] is 0 or >= 224)
            return false;
        address = parsed;
        return true;
    }
}

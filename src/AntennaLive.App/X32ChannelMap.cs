using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Tranche X32 de chaque lecteur pilotable au fader (X32-03) : conducteur A et B, puis cartouches 1 à 8.</summary>
public sealed class X32ChannelMap
{
    public const int ChannelCount = 32;

    /// <summary>Ordre stable du réglage enregistré.</summary>
    public static IReadOnlyList<PlayerId> Players { get; } =
        [PlayerId.DeckA, PlayerId.DeckB, .. Enumerable.Range(0, 8).Select(i => PlayerId.Cartridge1 + i)];

    public static X32ChannelMap Default { get; } = new([9, null, 13, 14, 15, 16, 17, 18, null, null]);

    private readonly int?[] channels;

    /// <param name="channels">Une tranche de 1 à 32 par lecteur, ou null. Une tranche ne pilote qu'un seul lecteur.</param>
    public X32ChannelMap(ReadOnlySpan<int?> channels)
    {
        if (channels.Length != Players.Count)
            throw new ArgumentException("Expected one entry per player.", nameof(channels));
        this.channels = channels.ToArray();
        int[] used = [.. this.channels.OfType<int>()];
        if (used.Any(channel => channel is < 1 or > ChannelCount) || used.Distinct().Count() != used.Length)
            throw new ArgumentException("Expected distinct channels from 1 to 32.", nameof(channels));
    }

    public int? this[PlayerId player]
    {
        get
        {
            for (int i = 0; i < channels.Length; i++)
            {
                if (Players[i] == player)
                    return channels[i];
            }
            return null;
        }
    }

    /// <summary>Lecteur piloté par cette tranche, ou null.</summary>
    public PlayerId? PlayerOf(int channel)
    {
        int index = Array.IndexOf(channels, channel);
        return index < 0 ? null : Players[index];
    }

    public int?[] ToArray() => (int?[])channels.Clone();
}

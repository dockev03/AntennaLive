namespace AntennaLive.Audio;

// Stable order for the versioned studio setting.
public enum PlayerId
{
    DeckA, DeckB,
    WallA, WallB, WallC, WallD,
    Cartridge1, Cartridge2, Cartridge3, Cartridge4, Cartridge5, Cartridge6, Cartridge7, Cartridge8,
    Preview
}

public sealed class RoutingMatrix
{
    public const int ChannelCount = 32;
    public const int PlayerCount = (int)PlayerId.Preview + 1;
    public static RoutingMatrix Default { get; } = new([1, 3, 5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 31]);

    // One-based left channels, as printed on the console. Right is always left + 1.
    private readonly int[] leftChannels;

    public RoutingMatrix(ReadOnlySpan<int> channels)
    {
        if (channels.Length != PlayerCount)
            throw new ArgumentException("Expected one stereo pair per player.", nameof(channels));

        leftChannels = channels.ToArray();
        int used = 0;
        foreach (int left in leftChannels)
        {
            if (left < 1 || left >= ChannelCount || left % 2 == 0 || (used & (1 << left)) != 0)
                throw new ArgumentException("Expected distinct stereo pairs from 1/2 to 31/32.", nameof(channels));
            used |= 1 << left;
        }
    }

    public int this[PlayerId id] => leftChannels[(int)id];
    public int[] ToArray() => (int[])leftChannels.Clone();
}

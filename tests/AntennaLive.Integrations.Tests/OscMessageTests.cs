using System.Text;
using AntennaLive.Integrations.X32;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class OscMessageTests
{
    // Octets écrits à la main : le client et le simulateur partagent le même codec, un aller-retour ne prouverait rien.
    public static TheoryData<string, object[], byte[]> Samples => new()
    {
        { "/info", [], "/info\0\0\0,\0\0\0"u8.ToArray() },
        { "/xremote", [], "/xremote\0\0\0\0,\0\0\0"u8.ToArray() },
        { "/ch/13/mix/fader", [0.75f], [.. "/ch/13/mix/fader\0\0\0\0,f\0\0"u8, 0x3F, 0x40, 0, 0] },
        { "/ch/13/mix/on", [1], [.. "/ch/13/mix/on\0\0\0,i\0\0"u8, 0, 0, 0, 1] },
        { "/a", [-2, "abcd"], [.. "/a\0\0,is\0"u8, 0xFF, 0xFF, 0xFF, 0xFE, .. "abcd\0\0\0\0"u8] }
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void MessagesMatchReferenceBytesBothWays(string address, object[] arguments, byte[] expected)
    {
        Assert.Equal(expected, new OscMessage(address, arguments).ToBytes());
        Assert.True(OscMessage.TryParse(expected, out var message));
        Assert.Equal(address, message.Address);
        Assert.Equal(arguments, message.Arguments);
    }

    [Fact]
    public void MissingTypeListIsAnEmptyMessage()
    {
        Assert.True(OscMessage.TryParse("/info\0\0\0"u8, out var message));
        Assert.Empty(message.Arguments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/info")] // sans zéro final
    [InlineData("/info\0")] // sans remplissage
    [InlineData("info\0\0\0\0")]
    [InlineData("#bundle\0")]
    [InlineData("/a\0\0f\0\0\0")] // liste de types sans virgule
    [InlineData("/a\0\0,f\0\0\0\0")] // float tronqué
    [InlineData("/a\0\0,s\0\0abc")] // chaîne sans zéro final
    [InlineData("/a\0\0,b\0\0\0\0\0\0")] // type non géré
    [InlineData("/a\0\0,\0\0\0\0\0\0\0")] // octets en trop
    public void MalformedPacketsAreRejectedWithoutThrowing(string packet) =>
        Assert.False(OscMessage.TryParse(Encoding.ASCII.GetBytes(packet), out _));

    [Fact]
    public void RandomAndTruncatedPacketsNeverThrow()
    {
        var random = new Random(6);
        byte[] valid = new OscMessage("/ch/13/mix/fader", 0.5f, 3, "texte").ToBytes();
        for (int length = 0; length < valid.Length; length++)
            Assert.False(length is not 0 and not 20 && OscMessage.TryParse(valid.AsSpan(0, length), out _));
        for (int i = 0; i < 20_000; i++)
        {
            byte[] packet = [.. valid];
            for (int change = 0; change < 4; change++)
                packet[random.Next(packet.Length)] = (byte)random.Next(256);
            OscMessage.TryParse(packet, out _);
        }
    }

    [Fact]
    public void InvalidOutgoingMessagesAreRefused()
    {
        Assert.Throws<ArgumentException>(() => new OscMessage("info"));
        Assert.Throws<ArgumentException>(() => new OscMessage("/a", 1.0));
        Assert.Throws<ArgumentException>(() => new OscMessage("/a", "é"));
        Assert.Throws<ArgumentException>(() => new OscMessage("/a", "a\0b"));
    }
}

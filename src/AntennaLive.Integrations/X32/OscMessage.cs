using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace AntennaLive.Integrations.X32;

/// <summary>Message OSC 1.0 réduit aux types que la X32 utilise ici (X32-01) : int32, float32 et chaîne ASCII.</summary>
public sealed class OscMessage
{
    public OscMessage(string address, params object[] arguments)
    {
        if (!IsText(address) || address.Length < 2 || address[0] != '/')
            throw new ArgumentException("Expected an OSC address starting with '/'.", nameof(address));
        foreach (object argument in arguments)
        {
            if (argument is not (int or float or string) || argument is string text && !IsText(text))
                throw new ArgumentException("Expected int, float or ASCII string arguments.", nameof(arguments));
        }
        Address = address;
        Arguments = arguments;
    }

    public string Address { get; }
    public IReadOnlyList<object> Arguments { get; }

    public byte[] ToBytes()
    {
        var bytes = new List<byte>(64);
        AppendText(bytes, Address);
        AppendText(bytes, "," + string.Concat(Arguments.Select(argument => argument switch
        {
            int => 'i',
            float => 'f',
            _ => 's'
        })));
        Span<byte> number = stackalloc byte[4];
        foreach (object argument in Arguments)
        {
            switch (argument)
            {
                case int value:
                    BinaryPrimitives.WriteInt32BigEndian(number, value);
                    bytes.AddRange(number);
                    break;
                case float value:
                    BinaryPrimitives.WriteSingleBigEndian(number, value);
                    bytes.AddRange(number);
                    break;
                case string value:
                    AppendText(bytes, value);
                    break;
            }
        }
        return [.. bytes];
    }

    /// <summary>Faux si le paquet est tronqué, mal formé ou d'un type non géré : il vient du réseau, il ne doit jamais lever.</summary>
    public static bool TryParse(ReadOnlySpan<byte> packet, [NotNullWhen(true)] out OscMessage? message)
    {
        message = null;
        if (!TryReadText(ref packet, out string? address) || address.Length < 2 || address[0] != '/')
            return false;
        if (packet.IsEmpty) // Les clients anciens omettent la liste de types d'un message sans argument.
        {
            message = new OscMessage(address);
            return true;
        }
        if (!TryReadText(ref packet, out string? types) || types.Length == 0 || types[0] != ',')
            return false;

        var arguments = new object[types.Length - 1];
        for (int i = 0; i < arguments.Length; i++)
        {
            char type = types[i + 1];
            if (type == 's')
            {
                if (!TryReadText(ref packet, out string? text))
                    return false;
                arguments[i] = text;
                continue;
            }
            if (type is not ('i' or 'f') || packet.Length < 4)
                return false;
            arguments[i] = type == 'i'
                ? (object)BinaryPrimitives.ReadInt32BigEndian(packet) // Sans ce type, l'entier serait converti en float.
                : BinaryPrimitives.ReadSingleBigEndian(packet);
            packet = packet[4..];
        }
        if (!packet.IsEmpty)
            return false;
        message = new OscMessage(address, arguments);
        return true;
    }

    private static bool IsText(string text) => text.All(character => character is > '\0' and <= '\x7f');

    private static void AppendText(List<byte> bytes, string text)
    {
        bytes.AddRange(Encoding.ASCII.GetBytes(text));
        do
            bytes.Add(0);
        while (bytes.Count % 4 != 0);
    }

    private static bool TryReadText(ref ReadOnlySpan<byte> packet, [NotNullWhen(true)] out string? text)
    {
        text = null;
        int length = packet.IndexOf((byte)0);
        if (length < 0)
            return false;
        int padded = (length / 4 + 1) * 4;
        if (padded > packet.Length || packet[..length].ContainsAnyExceptInRange((byte)1, (byte)0x7f))
            return false;
        text = Encoding.ASCII.GetString(packet[..length]);
        packet = packet[padded..];
        return true;
    }
}

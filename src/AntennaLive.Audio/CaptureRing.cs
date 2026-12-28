using System.Buffers.Binary;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>
/// Passage entre le thread de capture et le thread d'écriture : 4 s préallouées, un seul producteur et un seul
/// consommateur, puis conversion en PCM 16 bits de deux canaux au plus.
/// </summary>
internal sealed class CaptureRing
{
    private const int BufferedSeconds = 4;
    private static readonly Guid IeeeFloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly WaveFormat source;
    private readonly bool isFloat;
    private readonly byte[] ring;
    private readonly AutoResetEvent wake;
    private long received; // octets copiés dans le tampon, écrit par le seul thread de capture
    private long consumed; // octets repris, écrit par le seul thread d'écriture
    private volatile bool gaps;

    public CaptureRing(WaveFormat source, AutoResetEvent wake)
    {
        this.source = source;
        this.wake = wake;
        isFloat = source.Encoding == WaveFormatEncoding.IeeeFloat ||
            (source is WaveFormatExtensible extensible && extensible.SubFormat == IeeeFloatSubFormat);
        if (source.BlockAlign <= 0 || (isFloat ? source.BitsPerSample != 32 : source.BitsPerSample is not (16 or 24 or 32)))
            throw new NotSupportedException("Unsupported input format.");

        Format = new WaveFormat(source.SampleRate, 16, Math.Min(source.Channels, 2));
        ring = new byte[source.BlockAlign * source.SampleRate * BufferedSeconds];
    }

    /// <summary>Format écrit sur le disque.</summary>
    public WaveFormat Format { get; }

    /// <summary>Le disque n'a pas suivi : une partie du son manque.</summary>
    public bool HasGaps => gaps;

    /// <summary>Thread de capture : ni allocation, ni écriture disque, ni verrou.</summary>
    public void Push(ReadOnlySpan<byte> data)
    {
        long written = received;
        if (data.Length > ring.Length - (written - Volatile.Read(ref consumed)))
        {
            gaps = true;
            return;
        }
        int offset = (int)(written % ring.Length);
        int first = Math.Min(data.Length, ring.Length - offset);
        data[..first].CopyTo(ring.AsSpan(offset));
        data[first..].CopyTo(ring);
        Volatile.Write(ref received, written + data.Length);
        wake.Set();
    }

    /// <summary>Reprend au plus <paramref name="maxFrames"/> trames dans <paramref name="block"/>.</summary>
    public int Take(byte[] block, long maxFrames)
    {
        int count = (int)Math.Min((Volatile.Read(ref received) - consumed) / source.BlockAlign,
            Math.Min(block.Length / source.BlockAlign, maxFrames));
        if (count <= 0)
            return 0;
        int length = count * source.BlockAlign;
        int offset = (int)(consumed % ring.Length);
        int first = Math.Min(length, ring.Length - offset);
        ring.AsSpan(offset, first).CopyTo(block);
        ring.AsSpan(0, length - first).CopyTo(block.AsSpan(first));
        Volatile.Write(ref consumed, consumed + length);
        return count;
    }

    /// <summary>Tampons d'une passe d'écriture, à allouer une fois.</summary>
    public (byte[] Block, byte[] Converted) Scratch() =>
        (new byte[source.BlockAlign * 1024], new byte[1024 * Format.BlockAlign]);

    /// <summary>Convertit <paramref name="count"/> trames et rend le nombre d'octets produits.</summary>
    public int Convert(byte[] from, byte[] to, int count, out int peak)
    {
        int width = source.BitsPerSample / 8, max = 0, written = 0;
        for (int frame = 0; frame < count; frame++)
        {
            for (int channel = 0; channel < Format.Channels; channel++)
            {
                var sample = from.AsSpan(frame * source.BlockAlign + channel * width, width);
                short value = isFloat
                    ? (short)(Math.Clamp(BinaryPrimitives.ReadSingleLittleEndian(sample), -1f, 1f) * short.MaxValue)
                    // PCM entier : les deux octets de poids fort suffisent au 16 bits.
                    : BinaryPrimitives.ReadInt16LittleEndian(sample[^2..]);
                BinaryPrimitives.WriteInt16LittleEndian(to.AsSpan(written), value);
                written += sizeof(short);
                max = Math.Max(max, Math.Abs((int)value));
            }
        }
        peak = max;
        return written;
    }
}

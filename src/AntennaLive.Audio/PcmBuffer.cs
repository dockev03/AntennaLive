namespace AntennaLive.Audio;

// One decoder writes interleaved stereo samples, one render thread reads them.
// Neither cursor is published until the corresponding copy is complete.
internal sealed class PcmBuffer(int capacity)
{
    private readonly float[] samples = new float[capacity];
    private long written;
    private long consumed;
    private volatile bool complete;

    public int Free => samples.Length - (int)(written - Volatile.Read(ref consumed));
    public bool Complete => complete;
    public long WrittenFrames => Volatile.Read(ref written) / 2;
    public bool Drained => complete && consumed == Volatile.Read(ref written);
    public long UnreadFrames => (Volatile.Read(ref written) - Volatile.Read(ref consumed)) / 2;

    public void Finish() => complete = true;

    public void Write(ReadOnlySpan<float> source)
    {
        int start = (int)(written % samples.Length);
        int first = Math.Min(source.Length, samples.Length - start);
        source[..first].CopyTo(samples.AsSpan(start));
        source[first..].CopyTo(samples);
        Volatile.Write(ref written, written + source.Length);
    }

    public int Read(Span<float> destination)
    {
        int count = Math.Min(destination.Length, (int)(Volatile.Read(ref written) - consumed));
        int start = (int)(consumed % samples.Length);
        int first = Math.Min(count, samples.Length - start);
        samples.AsSpan(start, first).CopyTo(destination);
        samples.AsSpan(0, count - first).CopyTo(destination[first..]);
        Volatile.Write(ref consumed, consumed + count);
        return count;
    }
}

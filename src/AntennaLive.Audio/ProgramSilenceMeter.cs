namespace AntennaLive.Audio;

public sealed record SilenceSettings(bool Enabled = false, int ThresholdDb = -55, int Seconds = 5, int UsbPair = 1)
{
    public bool IsValid => ThresholdDb is >= -90 and <= -10 && Seconds is >= 1 and <= 120 &&
        UsbPair >= 1 && UsbPair < RoutingMatrix.ChannelCount && UsbPair % 2 == 1;
}

public enum ProgramSilence { Off, Unavailable, WaitingForSignal, Monitoring, Detected }

/// <summary>One audio writer, with wait-free snapshots for the control thread.</summary>
internal sealed class ProgramSilenceMeter(SilenceSettings settings, TimeProvider time)
{
    internal static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(1);
    private readonly float threshold = (float)Math.Pow(10, settings.ThresholdDb / 20.0);
    private readonly long requiredFrames = (long)settings.Seconds * Player.SampleRate;
    private int sequence;
    private long timestamp;
    private long quietFrames;
    private bool heard;
    private bool received;

    public int UsbPair => settings.UsbPair;

    public void Observe(ReadOnlySpan<float> interleaved) => Observe(interleaved, default, 2);

    public void Observe(ReadOnlySpan<float> left, ReadOnlySpan<float> right) => Observe(left, right, 1);

    private void Observe(ReadOnlySpan<float> first, ReadOnlySpan<float> second, int stride)
    {
        int frames = first.Length / stride;
        if (frames == 0)
            return;

        int trailing = 0;
        while (trailing < frames)
        {
            int index = frames - trailing - 1;
            float left = first[index * stride];
            float right = stride == 2 ? first[index * stride + 1] : second[index];
            if (!float.IsFinite(left) || !float.IsFinite(right))
            {
                Interlocked.Increment(ref sequence);
                received = heard = false;
                quietFrames = 0;
                Interlocked.Increment(ref sequence);
                return;
            }
            if (Math.Abs(left) >= threshold || Math.Abs(right) >= threshold)
                break;
            trailing++;
        }

        long now = time.GetTimestamp();
        Interlocked.Increment(ref sequence);
        if (!received || time.GetElapsedTime(timestamp, now) >= SignalTimeout)
        {
            heard = false;
            quietFrames = 0;
        }
        received = true;
        timestamp = now;
        heard |= trailing < frames;
        quietFrames = trailing < frames ? trailing : Math.Min(requiredFrames, quietFrames + frames);
        Interlocked.Increment(ref sequence);
    }

    public ProgramSilence Read()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int before = Volatile.Read(ref sequence);
            bool hasSamples = received;
            bool hasSound = heard;
            long last = timestamp;
            long quiet = quietFrames;
            if ((before & 1) != 0 || before != Interlocked.CompareExchange(ref sequence, 0, 0))
                continue;
            if (!hasSamples || time.GetElapsedTime(last) >= SignalTimeout)
                return ProgramSilence.Unavailable;
            if (!hasSound)
                return ProgramSilence.WaitingForSignal;
            return quiet >= requiredFrames ? ProgramSilence.Detected : ProgramSilence.Monitoring;
        }
        return ProgramSilence.Unavailable;
    }
}

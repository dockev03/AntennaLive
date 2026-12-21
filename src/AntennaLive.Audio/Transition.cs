namespace AntennaLive.Audio;

// Render thread only. Positions are stereo frames consumed, never wall time.
internal sealed class Transition
{
    private readonly float[] scratch = new float[2048];
    private DecodedTrack? outgoing;
    private float initialGain;
    private long overlap;
    private Envelope outgoingEnvelope;
    private long outgoingStart;
    private long mixedFrames;
    private bool naturalOverlap;
    private bool hardStart;
    private long releaseStart;
    private long releaseLength;
    private FadeSettings? releaseCurve;
    private float releaseGain = 1;

    public void Start(DecodedTrack? current, long position, DecodedTrack next, bool playing,
        long? forcedOverlap = null, bool natural = false, bool hardStart = false)
    {
        long length = current?.Length ?? 0;
        long count = Math.Min(forcedOverlap ?? FadeSettings.Frames(next.Fades.Crossfade),
            natural ? length - position : Math.Min(length - position, next.Length));
        var envelope = current == null ? default :
            new Envelope(current.Fades, length, AttackOverlap, current.FadeOutFrame);
        float release = ReleaseGain(position); // Un titre déjà en train de s'éteindre repart de son niveau réel.
        Reset();
        this.hardStart = hardStart;
        if (playing && current?.Buffer != null && !current.Failed && count > 0)
        {
            outgoing = current;
            outgoingEnvelope = envelope;
            outgoingStart = position;
            initialGain = envelope.Gain(position) * release;
            overlap = count;
            naturalOverlap = natural;
        }
        else
            current?.Retire();
    }

    public void Reset()
    {
        outgoing?.Retire();
        outgoing = null;
        overlap = 0;
        mixedFrames = 0;
        naturalOverlap = false;
        hardStart = false;
        releaseCurve = null;
        releaseGain = 1;
    }

    // A hard start (cart replacement) plays the incoming track at full gain while the outgoing one fades.
    private long AttackOverlap => naturalOverlap || hardStart ? 0 : overlap;

    public bool IsReleasing => releaseCurve is not null;

    public void SetAttack(long length) => overlap = length;

    public void SetRelease(long position, long length, FadeSettings curve)
    {
        releaseGain = ReleaseGain(position);
        releaseStart = position;
        releaseLength = length;
        releaseCurve = curve;
    }

    /// <summary>Gain du fondu de sortie à cette trame du titre (1 sans fondu de sortie).</summary>
    public float ReleaseGainAt(long position) => ReleaseGain(position);

    private float ReleaseGain(long position) => releaseCurve is { } curve
        ? releaseGain * curve.Gain(position - releaseStart, releaseLength, false) : 1;

    public long RenderLimit => releaseCurve is null ? long.MaxValue : releaseStart + releaseLength;
    public bool HasNaturalTail => naturalOverlap && outgoing is not null;

    public bool Apply(DecodedTrack track, long position, Span<float> samples)
    {
        var fades = track.Fades;
        var envelope = new Envelope(fades, track.Length, AttackOverlap, track.FadeOutFrame);
        if (outgoing is null && releaseCurve is null && envelope.IsFlat(position, samples.Length / 2))
            return true;

        for (int i = 0; i < samples.Length; i += 2)
        {
            long frame = position + i / 2;
            float gain = envelope.Gain(frame);
            if (releaseCurve is not null)
                gain *= ReleaseGain(frame);
            samples[i] *= gain;
            samples[i + 1] *= gain;
        }

        return MixOutgoing(position, samples, fades);
    }

    public void RenderTail(Span<float> samples) => MixOutgoing(mixedFrames, samples, FadeSettings.None);

    private bool MixOutgoing(long position, Span<float> samples, FadeSettings fades)
    {
        if (outgoing?.Buffer is not { } pcm)
            return true;
        bool supplied = true;
        int remaining = (int)Math.Min(overlap - position, samples.Length / 2);
        while (remaining > 0)
        {
            int count = Math.Min(remaining, scratch.Length / 2);
            int read = pcm.Read(scratch.AsSpan(0, count * 2));
            if (read < count * 2 && !pcm.Complete)
                supplied = false;
            for (int i = 0; i < read; i += 2)
            {
                long frame = position + i / 2;
                float gain = naturalOverlap
                    ? outgoingEnvelope.Gain(outgoingStart + frame)
                    : initialGain * fades.Gain(frame, overlap, false);
                samples[i] += scratch[i] * gain;
                samples[i + 1] += scratch[i + 1] * gain;
            }
            position += count;
            remaining -= count;
            samples = samples[(2 * count)..];
        }
        if (position >= overlap || pcm.Drained || outgoing.Failed)
        {
            outgoing.Retire();
            outgoing = null;
        }
        mixedFrames = position;
        return supplied;
    }

    private readonly struct Envelope(FadeSettings fades, long length, long overlap, long? fadeOutFrame)
    {
        private readonly long attack = overlap > 0 ? overlap : Math.Min(length, FadeSettings.Frames(fades.FadeIn));
        private readonly long release = fadeOutFrame is long start
            ? Math.Max(0, length - start)
            : Math.Min(Math.Max(0, length - overlap), FadeSettings.Frames(fades.FadeOut));

        public bool IsFlat(long position, int frames) =>
            position >= attack && (release == 0 || position + frames <= length - release);

        public float Gain(long position)
        {
            float gain = position < attack ? fades.Gain(position, attack, true) : 1;
            if (release > 0 && position >= length - release)
                gain = Math.Min(gain, fades.Gain(position - (length - release), release, false));
            return gain;
        }
    }
}

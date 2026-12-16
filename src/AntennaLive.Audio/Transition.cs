namespace AntennaLive.Audio;

// Render thread only. Positions are stereo frames consumed, never wall time.
internal sealed class Transition
{
    private readonly float[] scratch = new float[2048];
    private DecodedTrack? outgoing;
    private float initialGain;
    private long overlap;

    public void Start(DecodedTrack? current, long position, DecodedTrack next, bool playing)
    {
        long length = current?.Length ?? 0;
        long count = Math.Min(FadeSettings.Frames(next.Fades.Crossfade), Math.Min(length - position, next.Length));
        float gain = current == null ? 0 : new Envelope(current.Fades, length, overlap, current.FadeOutFrame).Gain(position);
        Reset();
        if (playing && current?.Buffer != null && !current.Failed && count > 0)
        {
            outgoing = current;
            initialGain = gain;
            overlap = count;
        }
        else
            current?.Retire();
    }

    public void Reset()
    {
        outgoing?.Retire();
        outgoing = null;
        overlap = 0;
    }

    public bool Apply(DecodedTrack track, long position, Span<float> samples)
    {
        var fades = track.Fades;
        var envelope = new Envelope(fades, track.Length, overlap, track.FadeOutFrame);
        if (envelope.IsFlat(position, samples.Length / 2))
            return true;

        for (int i = 0; i < samples.Length; i += 2)
        {
            float gain = envelope.Gain(position + i / 2);
            samples[i] *= gain;
            samples[i + 1] *= gain;
        }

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
                float gain = initialGain * fades.Gain(position + i / 2, overlap, false);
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

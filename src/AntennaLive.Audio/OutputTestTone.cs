namespace AntennaLive.Audio;

/// <summary>One shot, prepared outside the callback. Only the ASIO renderer advances its cursor.</summary>
internal sealed class OutputTestTone(RoutingMatrix routes, PlayerId id, bool right)
{
    private static readonly float[] Samples = CreateSamples();
    private readonly float[] samples = Samples;
    private readonly int channel = routes[id] - 1 + (right ? 1 : 0);
    private int position;

    internal RoutingMatrix Routes { get; } = routes;

    private static float[] CreateSamples()
    {
        const int frequency = 1000;
        const int rampFrames = Player.SampleRate / 200;
        var samples = new float[Player.SampleRate];
        double gain = Math.Pow(10, -24.0 / 20);
        for (int i = 0; i < samples.Length; i++)
        {
            double envelope = Math.Min(1.0, Math.Min(i, samples.Length - 1 - i) / (double)rampFrames);
            samples[i] = (float)(gain * envelope * Math.Sin(2 * Math.PI * frequency * i / Player.SampleRate));
        }
        return samples;
    }

    internal bool Write(Span<float> output, int frames)
    {
        int count = Math.Min(frames, samples.Length - position);
        for (int i = 0; i < count; i++)
            output[i * RoutingMatrix.ChannelCount + channel] = samples[position + i];
        position += count;
        return position == samples.Length;
    }
}

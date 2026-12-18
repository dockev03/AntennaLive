using AntennaLive.Core;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Audio;

internal sealed class DecodedTrack : IAsyncDisposable
{
    // Half a second of stereo PCM, independent of file length.
    private const int Capacity = Player.SampleRate;
    private const int BlockSamples = 2 * 1200;
    private const int ExcerptSeconds = 10;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool retired;
    private readonly Task worker;
    private volatile PcmBuffer? buffer;
    private volatile bool failed;

    private readonly bool loop;
    // Worker thread only: samples read since the last seek, to stop on an empty file.
    private long readSinceSeek;

    private DecodedTrack(string path, FadeSettings fades, PlaybackMarkers markers, PreviewPoint? preview,
        PlaybackDisplay? display, bool loop)
    {
        Fades = fades;
        Display = display;
        this.loop = loop;
        worker = Task.Factory.StartNew(() => Decode(path, markers, preview), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public PcmBuffer? Buffer => buffer;
    public FadeSettings Fades { get; }
    public bool Closed => worker.IsCompleted;
    // A looping track has no end: the render thread never computes a release against its length.
    public long Length => loop ? long.MaxValue : buffer is { Complete: true } pcm ? pcm.WrittenFrames : expectedFrames;
    public bool IsLoop => loop;
    public long? FadeOutFrame { get; private set; }
    public bool Failed => failed;
    public TimeSpan Duration { get; private set; }
    public TimeSpan? IntroLength { get; private set; }
    public TimeSpan? SegueOffset { get; private set; }
    public PlaybackDisplay? Display { get; }
    internal long? RundownId { get; set; }
    private long expectedFrames;

    public static async Task<DecodedTrack> OpenAsync(string path, FadeSettings fades, CancellationToken cancellationToken,
        PlaybackMarkers markers, PreviewPoint? preview, PlaybackDisplay? display, bool loop = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var track = new DecodedTrack(path, fades, markers, preview, display, loop);
        try
        {
            await track.ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return track;
        }
        catch
        {
            await track.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Only the render thread detaches a buffer. The decoder publishes its
    // replacement after seeking and filling it, so old samples cannot leak.
    public void Rewind() => buffer = null;

    // The callback only sets a flag. The worker closes the file itself.
    public void Retire() => retired = true;

    private void Decode(string path, PlaybackMarkers markers, PreviewPoint? preview)
    {
        try
        {
            using var reader = OpenReader(path);
            var (start, end) = PlaybackRange(reader.TotalTime, markers, preview);
            long firstFrame = FadeSettings.Frames(start);
            Duration = end - start;
            if (RundownTiming.SegueOffset(markers, start, end) is { } segue)
                SegueOffset = TimeSpan.FromSeconds((double)(FadeSettings.Frames(start + segue) - firstFrame) / Player.SampleRate);
            if (preview is null && markers.IntroEnd is { } intro && intro > start && intro <= end)
                IntroLength = intro - start;
            expectedFrames = FadeSettings.Frames(end) - firstFrame;
            long frameLimit = !loop && (preview.HasValue || markers.CueOut == end) ? expectedFrames : long.MaxValue;
            if (preview is null && markers.FadeOut is { } fade && fade >= start && fade < end)
                FadeOutFrame = Math.Min(FadeSettings.Frames(fade) - firstFrame, expectedFrames - 1);

            long startByte = (long)Math.Round(start.TotalSeconds * reader.WaveFormat.SampleRate) * reader.BlockAlign;
            if (startByte > 0)
                reader.Position = startByte;

            var block = new float[BlockSamples];
            while (!retired)
            {
                var source = ConvertToStereo(reader);
                readSinceSeek = 0;
                var pcm = new PcmBuffer(Capacity);
                Fill(pcm, ref source, reader, startByte, block, frameLimit);
                if (pcm.Drained)
                    throw new InvalidDataException("Empty audio stream.");

                buffer = pcm;
                ready.TrySetResult();
                while (buffer != null && !retired)
                {
                    Thread.Sleep(10);
                    if (!pcm.Complete)
                        Fill(pcm, ref source, reader, startByte, block, frameLimit);
                }

                if (!retired)
                    reader.Position = startByte;
            }
        }
        catch (Exception error)
        {
            failed = true;
            ready.TrySetException(error);
        }
    }

    private static (TimeSpan Start, TimeSpan End) PlaybackRange(TimeSpan duration, PlaybackMarkers markers,
        PreviewPoint? preview)
    {
        var (start, end) = RundownTiming.PlaybackRange(duration, markers);
        if (preview is null or PreviewPoint.Full)
            return (start, end);

        var excerptLength = TimeSpan.FromSeconds(ExcerptSeconds);
        start = preview switch
        {
            PreviewPoint.Start => start,
            PreviewPoint.End => end - start > excerptLength ? end - excerptLength : start,
            PreviewPoint.IntroEnd when markers.IntroEnd is { } introEnd && introEnd >= start && introEnd < end => introEnd,
            _ => throw new ArgumentOutOfRangeException(nameof(preview), "Preview position is unavailable.")
        };
        return (start, end - start > excerptLength ? start + excerptLength : end);
    }

    private void Fill(PcmBuffer pcm, ref ISampleProvider source, WaveStream reader, long startByte, float[] block,
        long frameLimit)
    {
        long remaining = frameLimit - pcm.WrittenFrames;
        while (remaining > 0 && pcm.Free >= block.Length && !retired)
        {
            int count = 2 * (int)Math.Min(remaining, block.Length / 2);
            int read = source.Read(block.AsSpan(0, count));
            if (read == 0)
            {
                // Loop: seek back and keep writing into the same ring, so the render thread never sees an end.
                if (loop && readSinceSeek > 0)
                {
                    reader.Position = startByte;
                    source = ConvertToStereo(reader);
                    readSinceSeek = 0;
                    continue;
                }
                pcm.Finish();
                break;
            }
            readSinceSeek += read;
            if ((read & 1) != 0)
                throw new InvalidDataException("Incomplete stereo frame.");
            pcm.Write(block.AsSpan(0, read));
            remaining -= read / 2;
        }
        if (remaining == 0)
            pcm.Finish();
    }

    internal static WaveStream OpenReader(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".wav" => new WaveFileReader(path),
            ".ogg" => new VorbisWaveReader(path),
            _ when OperatingSystem.IsWindows() => new MediaFoundationReader(path),
            _ => throw new PlatformNotSupportedException()
        };
    }

    private static ISampleProvider ConvertToStereo(WaveStream reader)
    {
        ISampleProvider source = reader.ToSampleProvider();
        if (source.WaveFormat.Channels is not (1 or 2))
            throw new NotSupportedException("Expected mono or stereo.");
        if (source.WaveFormat.SampleRate != Player.SampleRate)
            source = new WdlResamplingSampleProvider(source, Player.SampleRate);
        return source.WaveFormat.Channels == 1 ? source.ToStereo(1, 1) : source;
    }

    public ValueTask DisposeAsync()
    {
        Retire();
        return new ValueTask(worker);
    }
}

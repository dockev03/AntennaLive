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

    private DecodedTrack(string path, FadeSettings fades, bool? excerptFromEnd)
    {
        Fades = fades;
        worker = Task.Factory.StartNew(() => Decode(path, excerptFromEnd), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public PcmBuffer? Buffer => buffer;
    public FadeSettings Fades { get; }
    public bool Closed => worker.IsCompleted;
    public long Length => buffer is { Complete: true } pcm ? pcm.WrittenFrames : FadeSettings.Frames(Duration);
    public bool Failed => failed;
    public TimeSpan Duration { get; private set; }

    public static async Task<DecodedTrack> OpenAsync(string path, FadeSettings fades, CancellationToken cancellationToken,
        bool? excerptFromEnd = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var track = new DecodedTrack(path, fades, excerptFromEnd);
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

    private void Decode(string path, bool? excerptFromEnd)
    {
        try
        {
            using var reader = OpenReader(path);
            var excerptLength = TimeSpan.FromSeconds(ExcerptSeconds);
            var start = excerptFromEnd == true && reader.TotalTime > excerptLength
                ? reader.TotalTime - excerptLength : TimeSpan.Zero;
            Duration = excerptFromEnd.HasValue && reader.TotalTime > excerptLength
                ? excerptLength : reader.TotalTime;
            long startByte = (long)(start.TotalSeconds * reader.WaveFormat.SampleRate) * reader.BlockAlign;
            if (startByte > 0)
                reader.Position = startByte;

            var block = new float[BlockSamples];
            while (!retired)
            {
                var source = ConvertToStereo(reader);
                if (excerptFromEnd.HasValue)
                    source = new OffsetSampleProvider(source) { TakeSamples = ExcerptSeconds * Player.SampleRate * 2 };
                var pcm = new PcmBuffer(Capacity);
                Fill(pcm, source, block);
                if (pcm.Drained)
                    throw new InvalidDataException("Empty audio stream.");

                buffer = pcm;
                ready.TrySetResult();
                while (buffer != null && !retired)
                {
                    Thread.Sleep(10);
                    if (!pcm.Complete)
                        Fill(pcm, source, block);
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

    private void Fill(PcmBuffer pcm, ISampleProvider source, float[] block)
    {
        while (pcm.Free >= block.Length && !retired)
        {
            int read = source.Read(block);
            if (read == 0)
            {
                pcm.Finish();
                break;
            }
            if ((read & 1) != 0)
                throw new InvalidDataException("Incomplete stereo frame.");
            pcm.Write(block.AsSpan(0, read));
        }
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

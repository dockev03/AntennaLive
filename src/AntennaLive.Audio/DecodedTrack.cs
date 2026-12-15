using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Audio;

internal sealed class DecodedTrack : IAsyncDisposable
{
    // Half a second of stereo PCM, independent of file length.
    private const int Capacity = Player.SampleRate;
    private const int BlockSamples = 2 * 1200;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private volatile PcmBuffer? buffer;
    private volatile bool failed;

    private DecodedTrack(string path)
    {
        worker = Task.Factory.StartNew(() => Decode(path), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public PcmBuffer? Buffer => buffer;
    public bool Failed => failed;
    public TimeSpan Duration { get; private set; }

    public static async Task<DecodedTrack> OpenAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var track = new DecodedTrack(path);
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

    private void Decode(string path)
    {
        try
        {
            using var reader = OpenReader(path);
            Duration = reader.TotalTime;
            var block = new float[BlockSamples];
            var wait = stop.Token.WaitHandle;
            while (!stop.IsCancellationRequested)
            {
                var source = ConvertToStereo(reader);
                var pcm = new PcmBuffer(Capacity);
                Fill(pcm, source, block);
                if (pcm.Drained)
                    throw new InvalidDataException("Empty audio stream.");

                buffer = pcm;
                ready.TrySetResult();
                while (buffer != null && !wait.WaitOne(10))
                {
                    if (!pcm.Complete)
                        Fill(pcm, source, block);
                }

                if (!stop.IsCancellationRequested)
                    reader.Position = 0;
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
        while (pcm.Free >= block.Length && !stop.IsCancellationRequested)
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

    private static WaveStream OpenReader(string path)
    {
        if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            return new WaveFileReader(path);
        if (OperatingSystem.IsWindows())
            return new MediaFoundationReader(path);
        throw new PlatformNotSupportedException();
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

    public async ValueTask DisposeAsync()
    {
        stop.Cancel();
        await worker.ConfigureAwait(false);
        stop.Dispose();
    }
}

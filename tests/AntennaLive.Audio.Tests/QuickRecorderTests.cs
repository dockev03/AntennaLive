using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class QuickRecorderTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("recorder").FullName;
    private readonly FakeInput input = new(WaveFormat.CreateIeeeFloatWaveFormat(8000, 1));

    private string FilePath => Path.Combine(directory, "take.wav");

    public void Dispose() => Directory.Delete(directory, true);

    private QuickRecorder Recorder(Func<string, Stream>? createFile = null) => new(new FakeInputs(input), createFile);

    private static byte[] Samples(int count, float value)
    {
        var data = new byte[count * sizeof(float)];
        for (int i = 0; i < count; i++)
            BitConverter.TryWriteBytes(data.AsSpan(i * sizeof(float)), value);
        return data;
    }

    private static Task<RecordingResult> Finished(RecordingSession session) => session.Completion.WaitAsync(TimeSpan.FromSeconds(10));

    private static short[] Read(string path)
    {
        using var reader = new WaveFileReader(path);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        var bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);
        var samples = new short[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }

    [Fact]
    public async Task ReceivedSamplesAreWrittenToTheWaveFile()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        input.Send(Samples(800, 0.5f));
        session.Stop();

        var result = await Finished(session);

        Assert.Equal((FilePath, TimeSpan.FromMilliseconds(100), RecordingEnd.Stopped, false),
            (result.Path, result.Duration, result.End, result.HasGaps));
        var samples = Read(FilePath);
        Assert.Equal(800, samples.Length);
        Assert.All(samples, sample => Assert.Equal((short)16383, sample));
        Assert.True(input.Disposed);
    }

    [Fact]
    public async Task RecordingStopsAtTheDurationLimit()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromSeconds(1));
        input.Send(Samples(12000, 0.1f));

        var result = await Finished(session);

        Assert.Equal((RecordingEnd.LimitReached, TimeSpan.FromSeconds(1)), (result.End, result.Duration));
        Assert.Equal(8000, Read(FilePath).Length);
    }

    [Fact]
    public async Task ALostInputKeepsWhatWasRecorded()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        input.Send(Samples(400, 0.2f));
        input.Lose();

        var result = await Finished(session);

        Assert.Equal(RecordingEnd.InputLost, result.End);
        Assert.Equal(400, Read(result.Path!).Length);
    }

    [Fact]
    public async Task AFailingDiskEndsTheRecordingWithoutThrowing()
    {
        using var recorder = Recorder(path => new FailingStream(path));
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        input.Send(Samples(8000, 0.2f));

        Assert.Equal(RecordingEnd.WriteFailed, (await Finished(session)).End);
        Assert.True(input.Disposed);
    }

    [Fact]
    public async Task NothingCapturedLeavesNoFile()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        session.Stop();

        Assert.Null((await Finished(session)).Path);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public async Task ABufferOverflowIsReportedAsAGap()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        input.Send(Samples(100, 0.2f));
        input.Send(Samples(8000 * 5, 0.2f)); // plus que les 4 s du tampon
        session.Stop();

        Assert.True((await Finished(session)).HasGaps);
    }

    [Fact]
    public async Task ReceivingSoundDoesNotAllocate()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        var data = Samples(80, 0.2f);
        input.Send(data);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
            input.Send(data);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        session.Stop();
        await Finished(session);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public async Task OnlyOneRecordingRunsAtATime()
    {
        using var recorder = Recorder();
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));

        Assert.Throws<InvalidOperationException>(() => recorder.Start(null, FilePath, TimeSpan.FromMinutes(1)));

        session.Stop();
        await Finished(session);
    }

    [Theory]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public async Task IntegerInputsAreReducedToSixteenBits(int bits)
    {
        var integer = new FakeInput(new WaveFormat(8000, bits, 2));
        using var recorder = new QuickRecorder(new FakeInputs(integer));
        var session = recorder.Start(null, FilePath, TimeSpan.FromMinutes(1));
        var frame = new byte[bits / 8 * 2];
        BitConverter.TryWriteBytes(frame.AsSpan(bits / 8 - 2), (short)1234);
        BitConverter.TryWriteBytes(frame.AsSpan(frame.Length - 2), (short)-4321);
        integer.Send(frame);
        session.Stop();

        await Finished(session);

        Assert.Equal(new short[] { 1234, -4321 }, Read(FilePath));
    }

    private sealed class FakeInput(WaveFormat format) : IRecordingInput
    {
        private RecordingData? data;
        private Action? lost;

        public WaveFormat Format => format;
        public bool Disposed { get; private set; }

        public void Start(RecordingData data, Action lost) => (this.data, this.lost) = (data, lost);
        public void Send(byte[] bytes) => data!(bytes);
        public void Lose() => lost!();
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeInputs(IRecordingInput input) : IRecordingInputs
    {
        public IReadOnlyList<RecordingDevice> List() => [new("fake", "Fake")];
        public IRecordingInput Open(string? id) => input;
    }

    // L'en-tête passe, le premier bloc de son échoue : disque plein.
    private sealed class FailingStream(string path) : FileStream(path, FileMode.Create, FileAccess.Write)
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > 256)
                throw new IOException("Disk full.");
            base.Write(buffer);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count > 256)
                throw new IOException("Disk full.");
            base.Write(buffer, offset, count);
        }
    }
}

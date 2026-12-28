using System.Globalization;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

public sealed class AirBufferTests : IDisposable
{
    private const int Rate = 8000;
    private static readonly TimeSpan Retention = TimeSpan.FromMinutes(30);

    private readonly string folder = Directory.CreateTempSubdirectory("airbuffer").FullName;
    private readonly FakeClock clock = new();
    private readonly FakeInputs inputs = new();
    private AirBuffer? buffer;

    public void Dispose()
    {
        buffer?.Dispose();
        Directory.Delete(folder, true);
    }

    private AirBuffer Create(Func<long>? freeBytes = null, Func<string, Stream>? createFile = null) =>
        buffer = new AirBuffer(inputs, folder, clock, freeBytes ?? (() => long.MaxValue), createFile,
            segmentLength: TimeSpan.FromSeconds(1), retryDelay: TimeSpan.FromMilliseconds(20));

    private static async Task Until(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "Condition never met.");
            await Task.Delay(10);
        }
    }

    private async Task<FakeInput> StartedInput(int count = 1)
    {
        await Until(() => inputs.Opened.Count >= count && inputs.Opened[count - 1].IsStarted);
        return inputs.Opened[count - 1];
    }

    // La reprise ouvre une entrée à son rythme : on alimente la dernière ouverte jusqu'à ce que le son soit écrit.
    private Task FeedUntilActive(AirBuffer air) => Until(() =>
    {
        if (inputs.Opened is [.., { IsStarted: true } latest])
            latest.Send(new short[100]);
        return air.State == AirBufferState.Active;
    });

    private string[] Files() => [.. Directory.GetFiles(folder, "*.wav").Order(StringComparer.Ordinal)];

    private string Existing(TimeSpan age)
    {
        string path = Path.Combine(folder,
            (clock.Now - age).UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".wav");
        File.WriteAllBytes(path, [0]);
        return path;
    }

    private static short[] Samples(string path)
    {
        using var reader = new WaveFileReader(path);
        var bytes = new byte[reader.Length];
        reader.ReadExactly(bytes);
        var samples = new short[bytes.Length / 2];
        System.Buffer.BlockCopy(bytes, 0, samples, 0, bytes.Length);
        return samples;
    }

    [Fact]
    public async Task ConsecutiveFilesLoseNoSample()
    {
        var air = Create();
        air.Configure("usb", Retention);
        var input = await StartedInput();
        short[] sent = [.. Enumerable.Range(0, Rate * 5 / 2).Select(i => (short)(i % 30000))];

        input.Send(sent);
        await Until(() => air.State == AirBufferState.Active);
        air.Dispose();

        var files = Files();
        Assert.Equal(3, files.Length);
        Assert.Equal(sent, files.SelectMany(Samples));
        Assert.True(input.Disposed);
    }

    [Fact]
    public async Task WithoutAnInputNothingIsRecordedButOldFilesArePurged()
    {
        var old = Existing(TimeSpan.FromHours(2));
        var recent = Existing(TimeSpan.FromMinutes(10));
        var foreign = Path.Combine(folder, "Jingle.wav");
        File.WriteAllBytes(foreign, [0]);
        var air = Create();

        air.Configure(null, Retention);
        await Until(() => !File.Exists(old));

        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(foreign));
        Assert.Empty(inputs.Opened);
        Assert.Equal(AirBufferState.Off, air.State);
    }

    [Fact]
    public async Task ChangingTheDurationWhileRecordingPurgesAccordingly()
    {
        var twoHours = Existing(TimeSpan.FromHours(2));
        var air = Create();
        air.Configure("usb", TimeSpan.FromHours(4));
        var input = await StartedInput();
        input.Send(new short[Rate / 2]);
        await Until(() => air.State == AirBufferState.Active);
        Assert.True(File.Exists(twoHours));

        air.Configure("usb", Retention);
        input.Send(new short[Rate]); // change de fichier

        await Until(() => !File.Exists(twoHours));
        Assert.Single(inputs.Opened);
    }

    [Fact]
    public async Task ALowDiskDropsTheOldestSoundFirst()
    {
        var oldest = Existing(TimeSpan.FromHours(3));
        var older = Existing(TimeSpan.FromHours(2));
        var air = Create(() => File.Exists(oldest) ? 0 : long.MaxValue);
        air.Configure("usb", TimeSpan.FromHours(4));
        var input = await StartedInput();

        input.Send(new short[Rate / 2]);
        await Until(() => air.State == AirBufferState.Reduced);

        Assert.False(File.Exists(oldest));
        Assert.True(File.Exists(older));
    }

    [Fact]
    public async Task AFullDiskStopsTheBufferButKeepsTheLastHalfHourAndResumes()
    {
        var recent = Existing(TimeSpan.FromMinutes(10));
        long free = 0;
        var air = Create(() => Volatile.Read(ref free));
        air.Configure("usb", TimeSpan.FromHours(4));
        (await StartedInput()).Send(new short[Rate / 2]);

        await Until(() => air.State == AirBufferState.DiskError);
        Assert.True(File.Exists(recent));
        Assert.Equal([recent], Files());

        Volatile.Write(ref free, long.MaxValue);
        await FeedUntilActive(air);
    }

    [Fact]
    public async Task AFailingWriteIsReportedAndRetried()
    {
        bool failing = true;
        var air = Create(createFile: path => Volatile.Read(ref failing)
            ? throw new IOException("Disk gone.")
            : new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        air.Configure("usb", Retention);
        (await StartedInput()).Send(new short[100]);
        await Until(() => air.State == AirBufferState.DiskError);

        Volatile.Write(ref failing, false);

        await FeedUntilActive(air);
    }

    [Fact]
    public async Task ALostInputIsReportedAndPickedUpAgain()
    {
        var air = Create();
        var states = new List<AirBufferState>();
        air.StateChanged += state =>
        {
            lock (states)
                states.Add(state);
        };
        air.Configure("usb", Retention);
        var first = await StartedInput();
        first.Send(new short[400]);
        await Until(() => air.State == AirBufferState.Active);

        inputs.Missing = true;
        first.Lose();
        await Until(() => air.State == AirBufferState.InputLost);
        clock.Now += TimeSpan.FromSeconds(30);
        inputs.Missing = false;
        (await StartedInput(2)).Send(new short[400]);
        await Until(() => air.State == AirBufferState.Active);
        air.Dispose();

        Assert.Equal([400, 400], Files().Select(path => Samples(path).Length));
        Assert.Equal([AirBufferState.Starting, AirBufferState.Active, AirBufferState.InputLost, AirBufferState.Active], states);
    }

    [Fact]
    public async Task TheQuickRecorderRunsAlongside()
    {
        var air = Create();
        air.Configure("usb", Retention);
        var continuous = await StartedInput();
        using var recorder = new QuickRecorder(inputs);
        var take = Path.Combine(folder, "take.wav");
        var session = recorder.Start("usb", take, TimeSpan.FromMinutes(1));
        var quick = await StartedInput(2);

        continuous.Send(new short[300]);
        quick.Send(new short[500]);
        session.Stop();
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => air.State == AirBufferState.Active);
        air.Dispose();

        Assert.Equal(500, Samples(take).Length);
        Assert.Equal(300, Files().Where(path => path != take).Sum(path => Samples(path).Length));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(1441)]
    public void ADurationOutOfBoundsIsRefused(int minutes) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Create().Configure(null, TimeSpan.FromMinutes(minutes)));

    private sealed class FakeClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 18, 0, 0, TimeSpan.FromHours(1));
    }

    private sealed class FakeInput : IRecordingInput
    {
        private RecordingData? data;
        private Action? lost;

        public WaveFormat Format => new(Rate, 16, 1);
        public bool IsStarted => Volatile.Read(ref data) is not null;
        public bool Disposed { get; private set; }

        public void Start(RecordingData data, Action lost) => (this.lost, this.data) = (lost, data);

        public void Send(short[] samples)
        {
            var bytes = new byte[samples.Length * 2];
            System.Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
            data!(bytes);
        }

        public void Lose() => lost!();
        public void Dispose() => Disposed = true;
    }

    private sealed class FakeInputs : IRecordingInputs
    {
        private readonly List<FakeInput> opened = [];
        private volatile bool missing;

        public bool Missing { get => missing; set => missing = value; }

        public IReadOnlyList<FakeInput> Opened
        {
            get
            {
                lock (opened)
                    return [.. opened];
            }
        }

        public IReadOnlyList<RecordingDevice> List() => [new("usb", "USB")];

        public IRecordingInput Open(string? id)
        {
            if (Missing)
                throw new InvalidOperationException();
            var input = new FakeInput();
            lock (opened)
                opened.Add(input);
            return input;
        }
    }
}

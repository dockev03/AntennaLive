using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.Audio.Tests;

/// <summary>Carte du programme et casque en mixage interne (AUD-10, ADR-30).</summary>
public sealed class HeadphoneOutputTests : IAsyncDisposable
{
    private const float PreviewLevel = .5f;
    private const float ProgramLevel = .125f;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private readonly PulledDevice program = new();
    private readonly PulledDevice phones = new();
    private readonly PulledDevice backup = new();
    private readonly FakeAudioDevices devices;
    private readonly StudioOutput output;

    public HeadphoneOutputTests()
    {
        devices = new FakeAudioDevices(("program", program), ("phones", phones), ("backup", backup));
        output = new StudioOutput(players, () => throw new InvalidOperationException(), devices);
    }

    [Fact]
    public async Task PreviewGoesToTheHeadphonesAndNeverToTheProgram()
    {
        await StartAsync("phones", "backup");
        Assert.Equal(HeadphoneState.Main, output.Headphones);
        Assert.True(output.IsAudible(PlayerId.Preview));
        Assert.Same(players.MixProgram, program.Source);
        Assert.Same(players.HeadphoneSource, phones.Source);
        Assert.Null(backup.Source);

        await PlayProgramAsync();
        await PreviewAsync();
        Assert.Equal(ProgramLevel, program.Pull());
        Assert.Equal(PreviewLevel, phones.Pull());
        Assert.Equal(ProgramLevel, program.Pull());
        // Le programme ne consomme pas la pré-écoute : un seul bloc est passé au casque.
        Assert.Equal(PulledDevice.Frames, players[PlayerId.Preview].Snapshot.Frames);
    }

    [Fact]
    public async Task LosingTheHeadphonesContinuesTheExcerptOnTheBackupWithoutTouchingTheProgram()
    {
        await StartAsync("phones", "backup");
        await PlayProgramAsync();
        await PreviewAsync();
        phones.Pull();

        Lose("phones", phones);
        await UntilAsync(HeadphoneState.Backup);
        Assert.True(phones.Disposed);
        Assert.False(phones.OverlappedWith(backup));
        Assert.Equal(PreviewLevel, backup.Pull());
        Assert.Equal(2 * PulledDevice.Frames, players[PlayerId.Preview].Snapshot.Frames);
        Assert.Equal(OutputMode.Mix, output.Mode);
        Assert.Equal(ProgramLevel, program.Pull());
        Assert.False(program.Disposed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithoutAnyCardLeftThePreviewIsCutAndTheProgramContinues(bool hadBackup)
    {
        await StartAsync("phones", hadBackup ? "backup" : null);
        await PlayProgramAsync();
        await PreviewAsync();
        phones.Pull();
        Lose("phones", phones);
        if (hadBackup)
        {
            await UntilAsync(HeadphoneState.Backup);
            backup.Pull();
            Lose("backup", backup);
        }
        await UntilAsync(HeadphoneState.Missing);
        await UntilAsync(() => players[PlayerId.Preview].Snapshot.State == PlayerState.Empty);
        Assert.False(output.IsAudible(PlayerId.Preview));
        await Assert.ThrowsAsync<InvalidOperationException>(PreviewAsync);
        Assert.Equal(ProgramLevel, program.Pull());
        Assert.Equal(OutputMode.Mix, output.Mode);
        Assert.Equal(["program", "phones", .. hadBackup ? ["backup"] : Array.Empty<string>()], devices.Opened);
    }

    [Fact]
    public async Task BackupAlreadyMissingCutsAtOnce()
    {
        devices.Remove("backup");
        await StartAsync("phones", "backup");
        await PreviewAsync();
        phones.Pull();
        Lose("phones", phones);
        await UntilAsync(HeadphoneState.Missing);
    }

    [Fact]
    public async Task ReturningCardIsReopenedSilently()
    {
        await StartAsync("phones", null);
        await PreviewAsync();
        phones.Pull();
        Lose("phones", phones);
        await UntilAsync(HeadphoneState.Missing);

        devices.Restore("phones");
        await UntilAsync(HeadphoneState.Main);
        Assert.Equal(0, phones.Pull());
        await PreviewAsync();
        Assert.Equal(PreviewLevel, phones.Pull());
    }

    [Fact]
    public async Task MainCardIsTakenBackOnlyAtTheNextExcerpt()
    {
        devices.Remove("phones");
        await StartAsync("phones", "backup");
        Assert.Equal(HeadphoneState.Backup, output.Headphones);
        await PreviewAsync();
        devices.Restore("phones");
        await Task.Delay(1500); // Plus d'une période de surveillance : l'extrait en cours ne change pas de carte.
        Assert.Equal(HeadphoneState.Backup, output.Headphones);
        Assert.Equal(PreviewLevel, backup.Pull());

        await PreviewAsync();
        Assert.Equal(HeadphoneState.Main, output.Headphones);
        Assert.Equal(PreviewLevel, phones.Pull());
        Assert.True(backup.Disposed);
        Assert.False(backup.OverlappedWith(phones));
    }

    [Fact]
    public async Task CardRemovedWithoutAnyDriverNotificationIsDetected()
    {
        await StartAsync("phones", "backup");
        devices.Remove("phones");
        await UntilAsync(HeadphoneState.Backup);
        Assert.True(phones.Disposed);
    }

    [Fact]
    public async Task WindowsDefaultThatIsTheHeadphonesKeepsTheProgramAndRefusesTheHeadphones()
    {
        devices.DefaultId = "phones";
        await StartAsync("phones", null);
        Assert.Equal(OutputMode.Mix, output.Mode);
        Assert.Equal("phones", output.ProgramDevice?.Id);
        Assert.Same(players.MixProgram, phones.Source);
        Assert.Equal(HeadphoneState.Refused, output.Headphones);
        Assert.False(output.IsAudible(PlayerId.Preview));
        await Assert.ThrowsAsync<InvalidOperationException>(PreviewAsync);
        Assert.Equal(["phones"], devices.Opened);
    }

    [Fact]
    public async Task BackupThatIsTheProgramIsNeverOpened()
    {
        devices.DefaultId = "backup";
        await StartAsync("phones", "backup");
        Lose("phones", phones);
        await UntilAsync(HeadphoneState.Missing);
        Assert.Equal(["backup", "phones"], devices.Opened);
        Assert.Same(players.MixProgram, backup.Source);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingProgramCardNeverFallsBackToAnotherOne(bool mixOnly)
    {
        devices.Remove("program");
        devices.DefaultId = "phones";
        await output.SelectDevicesAsync(new MixDevices(Device("program"), Device("phones")), default);
        var error = await Assert.ThrowsAsync<ProgramDeviceMissingException>(() => output.StartAsync(mixOnly, default));
        Assert.Equal("Carte program", error.DeviceName);
        Assert.Equal(OutputMode.Offline, output.Mode);
        Assert.Empty(devices.Opened);

        devices.Restore("program");
        await output.StartAsync(mixOnly, default);
        Assert.Equal(["program", "phones"], devices.Opened);
    }

    [Fact]
    public async Task HeadphonesCanBeChosenDuringTheProgramAndCloseWithIt()
    {
        await output.StartAsync(true, default);
        Assert.Equal(HeadphoneState.Off, output.Headphones);
        await PlayProgramAsync();
        program.Pull();
        await output.SelectDevicesAsync(new MixDevices(null, Device("phones")), default);
        Assert.Equal(HeadphoneState.Main, output.Headphones);
        Assert.False(program.Disposed);
        Assert.Equal(ProgramLevel, program.Pull());

        await output.StopAsync(default);
        Assert.True(phones.Disposed);
        Assert.Equal(HeadphoneState.Off, output.Headphones);
    }

    [Fact]
    public async Task HeadphoneFailureNeverPreventsTheProgram()
    {
        phones.FailInit = true;
        await StartAsync("phones", null);
        Assert.Equal(OutputMode.Mix, output.Mode);
        Assert.Equal(HeadphoneState.Missing, output.Headphones);
        Assert.True(phones.Disposed);
    }

    [Fact]
    public async Task SameOutputCannotBeChosenTwice()
    {
        AudioDevice a = Device("a"), b = Device("b"), sameAsA = new("A", "autre nom");
        Assert.True(new MixDevices().IsValid);
        Assert.True(new MixDevices(a, b, Device("c")).IsValid);
        Assert.False(new MixDevices(a, sameAsA).IsValid);
        Assert.False(new MixDevices(a, b, a).IsValid);
        Assert.False(new MixDevices(null, b, b).IsValid);
        Assert.False(new MixDevices(a, null, b).IsValid);
        await Assert.ThrowsAsync<ArgumentException>(() => output.SelectDevicesAsync(new MixDevices(a, a), default));
        Assert.Equal(new MixDevices(), output.Devices);

        Assert.True(new MixDevices(a with { Adapter = "X" }, b with { Adapter = "X" }).SharesAdapter);
        Assert.False(new MixDevices(a with { Adapter = "X" }, b with { Adapter = "Y" }).SharesAdapter);
        Assert.False(new MixDevices(a, b).SharesAdapter);
    }

    private static AudioDevice Device(string id) => FakeAudioDevices.Describe(id);

    [Fact]
    public async Task H24ReturnReachesTheHeadphonesOnlyWithPflAndWithoutTitlePreview()
    {
        await StartAsync("phones", "backup");
        Assert.True(output.CanPflH24);
        Assert.False(output.HasConsolePairs); // Mixage interne : pas de paire pour la tranche d'écoute studio.
        await PlayProgramAsync();
        using var stream = await FakeStreamDecoder.PrimedAsync();

        players.H24Return.Route = new H24Route(stream, 29, Pfl: false);
        Assert.Equal(0, phones.Pull());
        players.H24Return.Route = new H24Route(stream, 29, Pfl: true);
        Assert.Equal(FakeStreamDecoder.Level, phones.Pull());
        Assert.Equal(ProgramLevel, program.Pull()); // Jamais dans le programme.

        await PreviewAsync();
        Assert.Equal(PreviewLevel, phones.Pull()); // Le PFL d'un titre coupe le retour.
    }

    private async Task StartAsync(string main, string? second)
    {
        await output.SelectDevicesAsync(new MixDevices(null, Device(main), second is null ? null : Device(second)), default);
        await output.StartAsync(true, default);
    }

    private void Lose(string id, PulledDevice device)
    {
        devices.Remove(id);
        device.Fail();
    }

    private async Task PlayProgramAsync()
    {
        await players[PlayerId.DeckA].LoadAsync(WriteWave("program", ProgramLevel), default);
        Assert.True(players[PlayerId.DeckA].TryPlay());
    }

    private Task PreviewAsync() => output.PreviewAsync(WriteWave("preview", PreviewLevel), default, PreviewPoint.Full, default);

    private string WriteWave(string name, float level)
    {
        string path = Path.Combine(directory.FullName, $"{name}.wav");
        if (File.Exists(path))
            return path;
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(48000, 2));
        float[] samples = [.. Enumerable.Repeat(level, 48000 * 2)];
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    private Task UntilAsync(HeadphoneState expected) => UntilAsync(() => output.Headphones == expected);

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 1000 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    public async ValueTask DisposeAsync()
    {
        await output.DisposeAsync();
        await players.DisposeAsync();
        directory.Delete(true);
    }

    /// <summary>Carte dont le test demande lui-même les blocs. Réouvrable, comme une carte rebranchée.</summary>
    private sealed class PulledDevice : IWavePlayer
    {
        public const int Frames = 64;
        private static long clock;
        private long openedAt;
        private long closedAt;

        public bool FailInit { get; set; }
        public bool Disposed { get; private set; }
        public IWaveProvider? Source { get; private set; }
        public PlaybackState PlaybackState { get; private set; }
        public WaveFormat OutputWaveFormat => Source!.WaveFormat;
        public float Volume { get; set; }
        public event EventHandler<StoppedEventArgs>? PlaybackStopped;

        public void Init(IWaveProvider waveProvider)
        {
            if (FailInit)
                throw new IOException();
            Source = waveProvider;
            Disposed = false;
            openedAt = Interlocked.Increment(ref clock);
        }

        public void Play() => PlaybackState = PlaybackState.Playing;
        public void Pause() => PlaybackState = PlaybackState.Paused;
        public void Stop() => PlaybackState = PlaybackState.Stopped;

        public void Fail()
        {
            Stop();
            PlaybackStopped?.Invoke(this, new StoppedEventArgs(new IOException()));
        }

        /// <summary>Un bloc uniforme ; renvoie sa valeur.</summary>
        public float Pull()
        {
            Assert.False(Disposed);
            var block = new float[2 * Frames];
            Array.Fill(block, float.NaN);
            Source!.Read(MemoryMarshal.AsBytes(block.AsSpan()));
            Assert.All(block, sample => Assert.Equal(block[0], sample));
            return block[0];
        }

        /// <summary>Cette carte était-elle encore ouverte quand <paramref name="next"/> l'a été ?</summary>
        public bool OverlappedWith(PulledDevice next) => closedAt == 0 || closedAt > next.openedAt;

        public void Dispose()
        {
            Disposed = true;
            closedAt = Interlocked.Increment(ref clock);
        }
    }
}

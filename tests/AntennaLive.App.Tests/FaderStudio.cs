using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.X32;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;

namespace AntennaLive.App.Tests;

/// <summary>Studio complet sans matériel : fausse sortie X-USB qui rend en continu, tranches et fader start réels.</summary>
internal sealed class FaderStudio : IAsyncDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory();
    private long nextMedia;

    /// <param name="console">Console réelle ou simulée ; une fausse console par défaut.</param>
    /// <param name="xUsb">Faux : aucun pilote X-USB, la sortie est le mixage interne (AUD-10).</param>
    public FaderStudio(IX32Console? console = null, bool xUsb = true)
    {
        Database = new StudioDatabase(Path.Combine(folder.FullName, "studio.db"));
        Settings = new SettingRepository(Database);
        Preferences = new X32Preferences(Settings);
        Output = xUsb
            ? new StudioOutput(Players, () => Driver, Devices)
            : new StudioOutput(Players, () => throw new InvalidOperationException(), Devices);
        Console = new FakeX32Console();
        var source = console ?? Console;
        Channels = new X32Channels(source, Preferences, TimeProvider.System);
        Faders = new FaderStartService(Channels, Preferences, source, Players, Output, NullLogger<FaderStartService>.Instance);
    }

    public StudioDatabase Database { get; }
    public SettingRepository Settings { get; }
    public X32Preferences Preferences { get; }
    public StudioPlayers Players { get; } = new();
    public StudioOutput Output { get; }
    public FakeAudioDevices Devices { get; } = new("shared-program", "shared-phones", "phones", "backup");
    public RenderingDriver Driver { get; } = new();
    public FakeX32Console Console { get; }
    public X32Channels Channels { get; }
    public FaderStartService Faders { get; }

    /// <summary>Conducteur A en 9, B en 10, cartouches 1 à 6 en 13 à 18, tous les faders baissés.</summary>
    public async Task StartAsync(bool online = true)
    {
        await Database.InitializeAsync(default);
        await Preferences.SaveChannelsAsync(new X32ChannelMap([9, 10, 13, 14, 15, 16, 17, 18, null, null]), 5, true, [1, 2], default);
        await Faders.StartAsync(default);
        if (online)
            await Output.StartAsync(false, default);
        Console.Connect();
    }

    public string WriteWave(double seconds, float level = .25f)
    {
        string path = Path.Combine(folder.FullName, Guid.NewGuid() + ".wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2));
        float[] samples = [.. Enumerable.Repeat(level, (int)(seconds * Player.SampleRate) * 2)];
        writer.WriteSamples(samples, 0, samples.Length);
        return path;
    }

    public MediaItem Media(string title, double seconds) =>
        new(++nextMedia, WriteWave(seconds), title, null, null, null, null, TimeSpan.FromSeconds(seconds).Ticks, null);

    public PlayerState State(PlayerId player) => Players[player].Snapshot.State;
    public bool IsPlaying(PlayerId player) => State(player) is PlayerState.Playing or PlayerState.Ending;

    public Task WhenAsync(PlayerId player, PlayerState state) => UntilAsync(() => State(player) == state, $"{player} {state}");

    public static async Task UntilAsync(Func<bool> condition, string what = "condition")
    {
        for (int i = 0; i < 500; i++)
        {
            if (condition())
                return;
            await Task.Delay(10);
        }
        Xunit.Assert.Fail($"Non atteint en 5 s : {what}.");
    }

    public async ValueTask DisposeAsync()
    {
        await Faders.StopAsync(default);
        Channels.Dispose();
        await Output.DisposeAsync();
        await Players.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        // Une lecture lancée par une fenêtre juste fermée peut encore tenir la base un instant : on lui laisse 5 s au plus.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                folder.Delete(true);
                return;
            }
            catch (IOException) when (attempt < 500)
            {
                await Task.Delay(10);
            }
        }
    }
}

/// <summary>Sortie 32 canaux qui demande un bloc à la fois depuis son propre thread, comme le pilote ASIO.</summary>
internal sealed class RenderingDriver : IXUsbDriver
{
    private const int Frames = 256;
    private Thread? thread;
    private volatile bool running;

    public int OutputChannels => RoutingMatrix.ChannelCount;
    public int InputChannels => 0;
    public bool IsOnline => running;
    public int? OutputLatencyFrames => null;

    /// <summary>Appelé après chaque bloc rendu, sur le thread de rendu.</summary>
    public Action<float[]>? Rendered { get; set; }

    public void Start(IWaveProvider source)
    {
        running = true;
        thread = new Thread(() =>
        {
            var samples = new float[Frames * RoutingMatrix.ChannelCount];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (long block = 1; running; block++)
            {
                source.Read(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()));
                Rendered?.Invoke(samples);
                // Cadence réelle : 256 trames à 48 kHz, soit 5,3 ms par bloc.
                while (running && clock.Elapsed.TotalSeconds < (double)block * Frames / Player.SampleRate)
                    Thread.Sleep(1);
            }
        })
        { IsBackground = true, Priority = ThreadPriority.Highest };
        thread.Start();
    }

    public void StartDuplex(StudioPlayers players, int firstInput) => throw new NotSupportedException();

    public void Dispose()
    {
        running = false;
        thread?.Join();
    }
}

/// <summary>Sortie Windows stéréo simulée, pour le mixage interne : même rendu continu que <see cref="RenderingDriver"/>.</summary>
internal sealed class RenderingDevice : IWavePlayer
{
    private const int Frames = 480;
    private IWaveProvider? source;
    private Thread? thread;
    private volatile bool running;

    public PlaybackState PlaybackState => running ? PlaybackState.Playing : PlaybackState.Stopped;
    public WaveFormat OutputWaveFormat => source!.WaveFormat;
    public float Volume { get; set; } = 1;
    public event EventHandler<StoppedEventArgs>? PlaybackStopped { add { } remove { } }

    public void Init(IWaveProvider waveProvider) => source = waveProvider;

    public void Play()
    {
        running = true;
        thread = new Thread(() =>
        {
            var block = new byte[Frames * source!.WaveFormat.BlockAlign];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (long count = 1; running; count++)
            {
                source.Read(block);
                while (running && clock.Elapsed.TotalSeconds < (double)count * Frames / Player.SampleRate)
                    Thread.Sleep(1);
            }
        })
        { IsBackground = true, Priority = ThreadPriority.Highest };
        thread.Start();
    }

    public void Pause() => throw new NotSupportedException();

    public void Stop()
    {
        running = false;
        thread?.Join();
    }

    public void Dispose() => Stop();
}

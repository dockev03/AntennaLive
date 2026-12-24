using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Audio;

public sealed class StudioPlayers : IWaveProvider, IAsyncDisposable
{
    private readonly Player[] players;
    private readonly PlaybackValidity validity;
    private readonly float[] scratch = new float[4096 * 2];
    private RoutingMatrix routing = RoutingMatrix.Default;
    private readonly RundownPlayback rundown;
    private volatile OutputTestTone? outputTest;

    internal bool TryStartOutputTest(RoutingMatrix routes, PlayerId id, bool right)
    {
        if (!ReferenceEquals(Routing, routes))
            return false;
        foreach (var player in players)
            if (player.Snapshot.State is PlayerState.Playing or PlayerState.Ending)
                return false;

        return Interlocked.CompareExchange(ref outputTest, new OutputTestTone(routes, id, right), null) is null;
    }

    internal void StopOutputTest() => outputTest = null;
    private readonly TimeProvider time;
    private readonly IClock? clock;
    internal volatile ProgramSilenceMeter? SilenceMeter;
    internal void ResetSilenceMeter(SilenceSettings settings) =>
        SilenceMeter = settings.Enabled ? new ProgramSilenceMeter(settings, time) : null;

    internal void ObserveXUsbProgram(int pair, ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (SilenceMeter is { } meter && meter.UsbPair == pair)
            meter.Observe(left, right);
    }
    public PlaybackStarts Starts { get; } = new();
    internal IWaveProvider MixProgram { get; }

    /// <summary>Retour H24 (AZC-12) : sur sa paire X-USB et sur la pré-écoute, jamais dans le programme.</summary>
    public H24Return H24Return { get; } = new();

    /// <summary>Source du casque en mixage interne : pré-écoute, puis retour H24.</summary>
    internal IWaveProvider HeadphoneSource { get; }

    /// <summary>Niveau du programme en mixage interne, mesuré avant l'écrêtage : plus de 1 = saturation (AUD-10).</summary>
    public LevelMeter ProgramLevels { get; } = new();

    /// <summary>Plus forte réduction du limiteur de sortie (AUD-13), console ou mixage interne.</summary>
    public LimiterReduction LimiterReduction { get; } = new();

    // Un limiteur par sortie, chacun lu par son seul thread de rendu (AUD-13).
    private readonly OutputLimiter consoleLimiter;
    private readonly OutputLimiter programLimiter;

    /// <summary>Réglage du limiteur ; nul tant que l'application n'en a donné aucun (sortie alors sans retard).</summary>
    public LimiterSettings? Limiter => programLimiter.Settings;

    /// <summary>Retard ajouté par le limiteur, qu'il soit actif ou coupé, à compter dans la latence (AUD-15).</summary>
    public TimeSpan LimiterDelay => Limiter is null ? TimeSpan.Zero : OutputLimiter.Delay;

    /// <summary>Depuis n'importe quel thread : le rendu prend le nouveau réglage au bloc suivant.</summary>
    public void ConfigureLimiter(LimiterSettings settings)
    {
        consoleLimiter.Configure(settings);
        programLimiter.Configure(settings);
    }

    public StudioPlayers(TimeProvider? time = null, IClock? clock = null)
    {
        this.time = time ?? TimeProvider.System;
        this.clock = clock;
        validity = new PlaybackValidity(this.time, clock);
        players = Enumerable.Range(0, RoutingMatrix.PlayerCount).Select(_ => new Player(validity)).ToArray();
        rundown = new RundownPlayback(players, validity);
        consoleLimiter = new OutputLimiter(RoutingMatrix.ChannelCount / 2, LimiterReduction);
        programLimiter = new OutputLimiter(1, LimiterReduction);
        MixProgram = new StereoMix(this);
        HeadphoneSource = new H24Return.HeadphoneSource(players[(int)PlayerId.Preview], H24Return);
    }

    public void SetMediaValidity(IEnumerable<KeyValuePair<long, MediaValidity>> periods) => validity.Replace(periods);

    public void SetMediaValidity(long id, MediaValidity period) => validity.Set(id, period);

    public void SynchronizeMediaValidity() => validity.Synchronize();

    /// <summary>Sons du portail en médiathèque (POR-08), depuis n'importe quel thread sauf celui du rendu.</summary>
    public void SetPortalSounds(IReadOnlyDictionary<long, PortalGate> sounds) => validity.SetPortal(sounds);

    /// <summary>Origine d'une chronique, nulle pour tout autre média.</summary>
    public AdBreakOrigin? PortalOrigin(long? mediaId) => validity.OriginOf(mediaId);

    public bool CanStartMedia(long? mediaId, TimeSpan delay = default) => validity.Allows(mediaId, delay);

    public Player this[PlayerId id] => players[(int)id];

    public async Task<RundownAudio> PrepareRundownAsync(PlayerId deck, MediaItem media, PlaybackDisplay display,
        CancellationToken token, long? rundownId = null)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)deck, (uint)PlayerId.DeckB);
        var track = await this[deck].PrepareRundownAsync(media, display, token).ConfigureAwait(false);
        track.RundownId = rundownId;
        return new RundownAudio(deck, track);
    }

    public void SetRundownLaunch(RundownLaunch? launch) => rundown.Publish(launch);

    /// <summary>
    /// Départ au fader (X32-02), depuis n'importe quel thread sauf celui du rendu. Le départ préparé par
    /// <see cref="SetRundownLaunch"/> reste en place. Un départ impossible au prochain bloc est abandonné, jamais différé.
    /// </summary>
    public void StartRundownNow(RundownLaunch launch) => rundown.PublishImmediate(launch);

    /// <summary>
    /// Heure dure (CON-14) : <paramref name="next"/> partira dans <paramref name="dueIn"/> en coupant les lecteurs du
    /// conducteur, même si l'interface ne répond plus. Republier recale l'échéance ; nul la retire.
    /// </summary>
    public void SetFixedLaunch(RundownAudio? current, RundownAudio? next, TimeSpan dueIn) =>
        rundown.PublishFixed(next is null ? null : new(current, next,
            time.GetTimestamp() + (long)Math.Round(dueIn.TotalSeconds * time.TimestampFrequency)));

    /// <summary>Enchaînement calé sur le temps (AUD-18) des fondus du conducteur.</summary>
    public BeatMixSettings BeatMix
    {
        get => rundown.BeatMixSettings;
        set => rundown.BeatMixSettings = value;
    }

    public FadeSettings DefaultFades
    {
        get => players[0].DefaultFades;
        set
        {
            foreach (var player in players)
                player.DefaultFades = value;
        }
    }

    /// <summary>Normalisation (MED-10) de tous les lecteurs, appliquée aux fichiers ouverts ensuite.</summary>
    public LoudnessSettings Loudness
    {
        get => players[0].Loudness;
        set
        {
            foreach (var player in players)
                player.Loudness = value;
        }
    }

    /// <summary>Traitement par catégorie (AUD-14) de tous les lecteurs, appliqué aux fichiers ouverts ensuite.</summary>
    public ITrackProcessingSource? ProcessingSource
    {
        get => players[0].ProcessingSource;
        set
        {
            foreach (var player in players)
                player.ProcessingSource = value;
        }
    }

    // Atténuation (CW-13) : gain actuel de chaque lecteur, lu et écrit par le seul thread de rendu.
    private readonly float[] duckGains = Enumerable.Repeat(1f, RoutingMatrix.PlayerCount).ToArray();
    private DuckSettings duck = DuckSettings.Default;

    /// <summary>Profondeur de l'atténuation par jingle (CW-13), prise par le rendu au bloc suivant.</summary>
    public DuckSettings Duck
    {
        get => Volatile.Read(ref duck);
        set => Volatile.Write(ref duck, value is { IsValid: true } ? value : throw new ArgumentOutOfRangeException(nameof(value)));
    }

    /// <summary>Lecteurs baissés par une case qui atténue : A/B et cartouches, jamais le cart wall ni la pré-écoute.</summary>
    internal static bool IsDuckable(PlayerId id) => id is PlayerId.DeckA or PlayerId.DeckB ||
        id is >= PlayerId.Cartridge1 and <= PlayerId.Cartridge8;

    /// <summary>Gain d'atténuation actuel d'un lecteur, 1 = aucune (lu par les tests et l'interface).</summary>
    public float DuckGain(PlayerId id) => Volatile.Read(ref duckGains[(int)id]);

    /// <summary>
    /// Micro ouvert (X32-04), pour la boucle d'intro (MED-09). Appelable depuis le thread réseau : seul un drapeau change.
    /// </summary>
    public bool MicOpen
    {
        get => players[0].IntroHold.MicOpen;
        set
        {
            foreach (var player in players)
                player.IntroHold.MicOpen = value;
        }
    }

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, RoutingMatrix.ChannelCount);

    public RoutingMatrix Routing
    {
        get => Volatile.Read(ref routing);
        set => Volatile.Write(ref routing, value ?? throw new ArgumentNullException(nameof(value)));
    }

    // One consumer, one immutable routing snapshot per driver callback.
    public int Read(Span<byte> buffer)
    {
        Render(buffer, RoutingMatrix.ChannelCount, Routing);
        consoleLimiter.Process(MemoryMarshal.Cast<byte, float>(buffer), RoutingMatrix.ChannelCount);
        return buffer.Length;
    }

    // Each player adds to its own pair (console) or to the same pair (internal mix, no routes).
    // Preview never reaches the mix: it would go on air. The headphone device is then its only consumer (ADR-30),
    // so not even its commands may be read here.
    private void Render(Span<byte> buffer, int stride, RoutingMatrix? routes)
    {
        buffer.Clear();
        var output = MemoryMarshal.Cast<byte, float>(buffer);
        int mixed = routes is null ? (int)PlayerId.Preview : players.Length;
        for (int i = 0; i < mixed; i++)
            players[i].ApplyCommands();
        rundown.StartImmediate();
        var test = routes is null ? null : outputTest;
        var launch = rundown.Request;
        long untilFixed = rundown.FramesToFixed(time);
        var duckSettings = Duck;
        while (output.Length >= stride)
        {
            if (untilFixed <= 0)
            {
                rundown.StartFixed();
                untilFixed = long.MaxValue;
            }
            int frames = (int)Math.Min(Math.Min(output.Length / stride, scratch.Length / 2), untilFixed);
            frames = rundown.LimitFrames(ref launch, frames);
            var stereo = scratch.AsSpan(0, frames * 2);
            bool busy = test is not null && !ReferenceEquals(test.Routes, routes);
            // Décidé avant le rendu du bloc : un jingle lancé par une commande de ce callback baisse déjà ce bloc.
            bool ducking = false;
            for (int i = (int)PlayerId.WallA; i <= (int)PlayerId.WallD; i++)
                ducking |= players[i].RenderDucks;
            for (int i = 0; i < mixed; i++)
            {
                bool running = test is not null && players[i].RenderState is PlayerState.Playing or PlayerState.Ending;
                bool rendered = players[i].Render(MemoryMarshal.AsBytes(stereo),
                    i == (int)PlayerId.Preview ? null : Starts, (PlayerId)i, clock, time);
                busy |= running || rendered;
                if (IsDuckable((PlayerId)i))
                    ApplyDuck(i, stereo, ducking ? duckSettings.Gain : 1f, duckSettings.Gain);
                int offset = routes is null ? 0 : routes[(PlayerId)i] - 1;
                for (int sample = 0; sample < stereo.Length; sample += 2, offset += stride)
                {
                    output[offset] += stereo[sample];
                    output[offset + 1] += stereo[sample + 1];
                }
            }
            if (routes is not null)
                H24Return.RenderConsole(output, stride, frames, routes, H24Return.IsIdle(players[(int)PlayerId.Preview].RenderState));
            if (test is not null)
            {
                if (busy || (ReferenceEquals(outputTest, test) && test.Write(output, frames)))
                {
                    Interlocked.CompareExchange(ref outputTest, null, test);
                    test = null;
                }
            }
            output = output[(frames * stride)..];
            untilFixed -= frames;
        }
    }

    // Rampe linéaire en gain : l'attaque va de 1 au plancher en DuckSettings.Attack, le relâchement en DuckSettings.Release.
    private void ApplyDuck(int player, Span<float> stereo, float target, float floor)
    {
        float gain = duckGains[player];
        if (gain == target)
        {
            if (gain != 1f)
                foreach (ref float sample in stereo)
                    sample *= gain;
            return;
        }
        float span = Math.Max(1f - floor, 1e-3f);
        float step = target < gain
            ? span / (float)(DuckSettings.Attack.TotalSeconds * Player.SampleRate)
            : span / (float)(DuckSettings.Release.TotalSeconds * Player.SampleRate);
        for (int sample = 0; sample + 1 < stereo.Length; sample += 2)
        {
            gain = target < gain ? Math.Max(target, gain - step) : Math.Min(target, gain + step);
            stereo[sample] *= gain;
            stereo[sample + 1] *= gain;
        }
        Volatile.Write(ref duckGains[player], gain);
    }

    /// <summary>
    /// Mixage interne (AUD-10) : tous les lecteurs sauf la pré-écoute, à gain unité. Le niveau est mesuré avant le
    /// limiteur (AUD-13), pour que SAT signale encore une somme trop forte ; la borne à la pleine échelle reste en dernier.
    /// </summary>
    private sealed class StereoMix(StudioPlayers studio) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2);

        public int Read(Span<byte> buffer)
        {
            studio.Render(buffer, 2, null);
            var program = MemoryMarshal.Cast<byte, float>(buffer);
            studio.ProgramLevels.Add(program);
            studio.programLimiter.Process(program, 2);
            foreach (ref float sample in program)
                sample = Math.Clamp(sample, -1f, 1f);
            studio.SilenceMeter?.Observe(program);
            return buffer.Length;
        }
    }

    // Only after the device has drained its callbacks. Drain pending Play commands
    // before pausing so even a previously full queue cannot resume on a new device.
    internal void PauseAll()
    {
        SetRundownLaunch(null);
        rundown.PublishImmediate(null);
        rundown.PublishFixed(null);
        foreach (var player in players)
        {
            player.Read([]);
            player.TryPause();
            player.Read([]);
        }
        Array.Fill(duckGains, 1f);
        // Le son retardé de la session précédente ne doit pas repartir à la prochaine activation.
        consoleLimiter.Reset();
        programLimiter.Reset();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var player in players)
            await player.DisposeAsync().ConfigureAwait(false);
    }
}

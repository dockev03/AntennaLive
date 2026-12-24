using System.Runtime.InteropServices;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Audio;

public enum PlayerState { Empty, Loaded, Playing, Paused, Ending, Played }

public sealed record PlaybackDisplay(string Title, string? Artist = null, string? CategoryColor = null)
{
    public long? MediaId { get; init; }
    public Guid? RundownItemId { get; init; }
    public OnAirDeskOrigin? OnAirDesk { get; init; }
    public bool IsBackup { get; init; }
    /// <summary>Passage toujours joué à vitesse normale (son d'un écran publicitaire, POR-04) : les réglages sont ignorés.</summary>
    public bool FixedSpeed { get; init; }
    /// <summary>Son du plan du portail, à citer dans le passage réel envoyé (POR-05).</summary>
    public AdBreakOrigin? AdBreak { get; init; }
    /// <summary>Groupe exclusif du cart wall (CW-12), 0 = aucun : lu par l'interface, jamais par le rendu.</summary>
    public int ExclusiveGroup { get; init; }
}

public readonly record struct PlayerSnapshot(PlayerState State, long Frames, TimeSpan Duration,
    long Underruns, bool DecodeFailed)
{
    public TimeSpan Position => TimeSpan.FromSeconds((double)Frames / Player.SampleRate);
    public PlaybackDisplay? Display { get; init; }
    public long StartOrder { get; init; }
    /// <summary>Passage journalisé en cours, 0 sinon (POR-05) ; le même après une pause.</summary>
    public long Passage { get; init; }
    /// <summary>Trames du passage réellement sorties, à toute vitesse, sans les pauses ni les trous.</summary>
    public long Heard { get; init; }
    public TimeSpan? IntroLength { get; init; }
    /// <summary>Le titre peut boucler son intro (MED-09) et ne l'a pas encore dépassée.</summary>
    public bool CanLoopIntro { get; init; }
    /// <summary>Le titre boucle son intro tant que le micro est ouvert (option du titre).</summary>
    public bool MicLoop { get; init; }

    private readonly double speed;

    /// <summary>Vitesse de lecture (AUD-16), 1 = vitesse d'origine. Position et durée restent en temps du titre.</summary>
    public double Speed { get => speed > 0 ? speed : 1; init => speed = value; }

    /// <summary>Master tempo (AUD-19) : la vitesse change le tempo sans changer la hauteur.</summary>
    public bool MasterTempo { get; init; }

    /// <summary>Temps réel avant la fin de l'intro, à la vitesse en cours.</summary>
    public TimeSpan? IntroRemaining => IntroLength is { } length && Position < length ? (length - Position) / Speed : null;

    /// <summary>Temps réel avant la fin du titre, à la vitesse en cours.</summary>
    public TimeSpan Remaining => Position < Duration ? (Duration - Position) / Speed : TimeSpan.Zero;
}

public sealed class Player : IWaveProvider, IAsyncDisposable
{
    public const int SampleRate = 48_000;
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);

    private readonly PlaybackValidity? validity;

    public Player() { }

    internal Player(PlaybackValidity validity) => this.validity = validity;

    public bool CanStartMedia(long? mediaId) => validity?.Allows(mediaId) != false;

    /// <summary>Son du plan du portail : entier, à vitesse normale, sans repères ni fondu (contrat studio-v1).</summary>
    public bool IsPlanSound(PlaybackDisplay? display) =>
        display is not null && (display.FixedSpeed || validity?.OriginOf(display.MediaId) is not null);

    private readonly EngineCommandQueue commands = new();
    private readonly Lock control = new();
    private readonly List<DecodedTrack> owned = [];
    private readonly List<DecodedTrack> rundownOwned = [];
    private DecodedTrack? prepared;
    private FadeSettings defaultFades = FadeSettings.None;
    private LoudnessSettings loudness = LoudnessSettings.Default;
    private bool disposed;

    public FadeSettings DefaultFades
    {
        get => Volatile.Read(ref defaultFades);
        set => Volatile.Write(ref defaultFades, value ?? throw new ArgumentNullException(nameof(value)));
    }

    /// <summary>Normalisation à la lecture (MED-10), prise à l'ouverture de chaque fichier.</summary>
    public LoudnessSettings Loudness
    {
        get => Volatile.Read(ref loudness);
        set => Volatile.Write(ref loudness, value ?? throw new ArgumentNullException(nameof(value)));
    }

    private ITrackProcessingSource? processingSource;

    /// <summary>Traitement par catégorie (AUD-14), demandé à l'ouverture de chaque fichier de la médiathèque.</summary>
    public ITrackProcessingSource? ProcessingSource
    {
        get => Volatile.Read(ref processingSource);
        set => Volatile.Write(ref processingSource, value);
    }

    // Hors du rendu, avant le décodage. Une panne ne doit jamais empêcher la lecture : le titre part sans traitement.
    private async Task<ProcessingParameters?> ProcessingAsync(long? mediaId, CancellationToken token)
    {
        if (mediaId is not { } id || ProcessingSource is not { } source)
            return null;
        try
        {
            return await source.ResolveAsync(id, token).ConfigureAwait(false) is { IsValid: true } valid ? valid : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return null;
        }
    }

    private double requestedSpeed = 1;

    /// <summary>
    /// Varispeed (AUD-16), de 0,92 à 1,08 par pas de 0,001, depuis n'importe quel thread : le rendu glisse vers la
    /// nouvelle vitesse sur le bloc suivant. Vaut pour le passage en cours : chaque nouveau titre repart à 1.
    /// </summary>
    public double Speed
    {
        get => Volatile.Read(ref requestedSpeed);
        set
        {
            if (IsPlanSound(Snapshot.Display))
                return;
            Volatile.Write(ref requestedSpeed, Varispeed.Clamp(value));
            Interlocked.Increment(ref speedGestures); // Un geste reprend la main sur le retour au tempo (AUD-18).
        }
    }

    private long speedGestures;
    private volatile bool masterTempo = true;

    /// <summary>
    /// Master tempo (AUD-19), depuis n'importe quel thread : la vitesse change le tempo sans changer la hauteur, corrigée
    /// au décodage (sensible après l'avance du décodeur, 0,5 s au plus). Vaut pour le passage en cours : chaque nouveau
    /// titre repart avec <see cref="MasterTempoByDefault"/>.
    /// </summary>
    public bool MasterTempo
    {
        get => masterTempo;
        set => masterTempo = value;
    }

    /// <summary>Master tempo de chaque nouveau passage : actif (décision de l'utilisateur, 23h) ; les tests de phase l'ôtent.</summary>
    internal bool MasterTempoByDefault { get; set; } = true;

    // Thread du rendu : échange des basses pendant un enchaînement calé (AUD-18).
    private readonly BassSwap bassSwap = new();
    // Thread du rendu : retour progressif au tempo d'origine après un enchaînement calé (AUD-18).
    private bool ramping;
    private long rampHold;
    private double rampStep;
    private long rampGesture;

    /// <summary>Boucle d'intro de ce lecteur (MED-09).</summary>
    public IntroHold IntroHold { get; } = new();

    /// <summary>Niveau de ce lecteur après ses fondus, avant tout mélange (AUD-08).</summary>
    public LevelMeter Levels { get; } = new();

    public bool HasNext
    {
        get { lock (control) return prepared != null; }
    }

    public bool IsPreparedOutsideValidity
    {
        get { lock (control) return !CanStartMedia(prepared?.Display?.MediaId); }
    }

    // Render-thread ownership starts here. Only the snapshot crosses back.
    private DecodedTrack? track;
    private readonly Transition transition = new();
    private readonly Varispeed varispeed = new();
    // Dernière trame rendue en direct : la trame précédente du varispeed quand il prend le relais.
    private float lastLeft;
    private float lastRight;
    private PlayerState state;
    private long frames;
    private long underruns;
    private int version;
    private PlayerSnapshot snapshot;
    private static long playbackOrder;
    private long startOrder;
    private bool starting;
    private long passage;
    private long heard;
    // Un passage ne s'ouvre que dans Render, qui commence par vider cette place : une seule suffit.
    private PlaybackEnd? closed;

    public PlayerSnapshot Snapshot
    {
        get
        {
            while (true)
            {
                int before = Volatile.Read(ref version);
                var value = snapshot;
                Thread.MemoryBarrier();
                if ((before & 1) == 0 && before == Volatile.Read(ref version))
                    return value;
            }
        }
    }

    public Task LoadAsync(string path, CancellationToken cancellationToken, FadeSettings? fades = null,
        PlaybackDisplay? display = null, MediaLoudness loudness = default) =>
        OpenAsync(path, false, fades, cancellationToken, display: display, gain: Loudness.Gain(loudness));

    public Task PreloadAsync(string path, CancellationToken cancellationToken, FadeSettings? fades = null,
        PlaybackMarkers markers = default, PlaybackDisplay? display = null, MediaLoudness loudness = default,
        bool introLoop = false) =>
        OpenAsync(path, true, fades, cancellationToken, markers, display: display, gain: Loudness.Gain(loudness),
            hold: IntroHold, micLoop: introLoop);

    internal Task PlayPreviewAsync(string path, PlaybackMarkers markers, PreviewPoint point,
        Func<bool> canPlay, CancellationToken token, MediaLoudness loudness = default, long? mediaId = null) =>
        OpenAsync(path, false, FadeSettings.None, token, markers, point, canPlay, gain: Loudness.Gain(loudness),
            mediaId: mediaId);

    internal async Task<DecodedTrack> PrepareRundownAsync(MediaItem media, PlaybackDisplay display,
        CancellationToken token)
    {
        var processing = await ProcessingAsync(media.Id, token).ConfigureAwait(false);
        bool plan = IsPlanSound(display);
        var next = await DecodedTrack.OpenAsync(media.Path, plan ? FadeSettings.None : DefaultFades, token,
            plan ? default : media.PlayMarkers, null, display, gain: Loudness.Gain(media.Loudness), hold: IntroHold,
            micLoop: !plan && media.IntroLoop, processing: processing, grid: plan ? null : media.Grid,
            gridReliable: !plan && media.GridIsReliable, tempo: true).ConfigureAwait(false);
        try
        {
            lock (control)
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(disposed, this);
                rundownOwned.RemoveAll(item => item.Closed);
                rundownOwned.Add(next);
            }
            return next;
        }
        catch
        {
            await next.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task OpenAsync(string path, bool preload, FadeSettings? fades, CancellationToken token,
        PlaybackMarkers markers = default, PreviewPoint? preview = null, Func<bool>? canPlay = null,
        PlaybackDisplay? display = null, float gain = 1, IntroHold? hold = null, bool micLoop = false,
        long? mediaId = null)
    {
        var processing = await ProcessingAsync(mediaId ?? display?.MediaId, token).ConfigureAwait(false);
        // La préécoute choisit son propre extrait ; à l'antenne, un son du plan passe en entier.
        bool plan = preview is null && IsPlanSound(display);
        var next = await DecodedTrack.OpenAsync(path, plan ? FadeSettings.None : fades ?? DefaultFades, token,
            plan ? default : markers, preview, display, gain: gain, hold: hold, micLoop: !plan && micLoop,
            processing: processing, tempo: true).ConfigureAwait(false);
        DecodedTrack[] previous;
        try
        {
            lock (control)
            {
                token.ThrowIfCancellationRequested();
                ObjectDisposedException.ThrowIf(disposed, this);
                if (canPlay?.Invoke() == false)
                    throw new InvalidOperationException("The selected audio output is no longer active.");
                if (preload)
                {
                    owned.RemoveAll(item => item.Closed);
                    previous = prepared == null ? [] : [prepared];
                    if (prepared != null)
                        owned.Remove(prepared);
                    prepared = next;
                }
                else
                {
                    var kind = preview.HasValue ? CommandKind.PlayPreview : CommandKind.Load;
                    if (!commands.TryEnqueue(new EngineCommand(kind, next)))
                        throw new InvalidOperationException("Audio command queue full.");
                    previous = DetachAll();
                }
                owned.Add(next);
            }
        }
        catch
        {
            await next.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        await CloseAsync(previous).ConfigureAwait(false);
    }

    public bool TryStartNext()
    {
        lock (control)
        {
            if (prepared == null || !CanStartMedia(prepared.Display?.MediaId) || !commands.TryEnqueue(new EngineCommand(CommandKind.StartNext, prepared)))
                return false;
            prepared = null;
            return true;
        }
    }

    public ValueTask UnloadAsync()
    {
        DecodedTrack[] previous;
        lock (control)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!commands.TryEnqueue(new EngineCommand(CommandKind.Unload)))
                throw new InvalidOperationException("Audio command queue full.");
            previous = DetachAll();
        }
        return CloseAsync(previous);
    }

    private DecodedTrack[] DetachAll()
    {
        var previous = owned.ToArray();
        owned.Clear();
        prepared = null;
        return previous;
    }

    private static async ValueTask CloseAsync(DecodedTrack[] tracks)
    {
        foreach (var item in tracks)
            item.Retire();
        foreach (var item in tracks)
            await item.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Cart wall start: opens the file off the render thread, then plays it at full gain at once while any
    /// current sound fades out over <paramref name="fadeOut"/> (zero = hard cut). Also starts an idle lane.
    /// <paramref name="gainDb"/> is the button's own gain (CW-11), applied on top of the loudness normalisation.
    /// <paramref name="ducks"/> lowers the A/B decks and cartridges while this sound plays (CW-13).
    /// </summary>
    public async Task PlayReplacingAsync(string path, TimeSpan fadeOut, PlaybackDisplay? display, bool loop,
        CancellationToken token, MediaLoudness loudness = default, Func<bool>? canPlay = null, double gainDb = 0,
        bool ducks = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fadeOut, TimeSpan.Zero);
        if (!CanStartMedia(display?.MediaId))
            throw new InvalidOperationException("The media is outside its broadcast dates.");
        var fades = new FadeSettings(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, DefaultFades.Curve);
        var processing = await ProcessingAsync(display?.MediaId, token).ConfigureAwait(false);
        loop &= !IsPlanSound(display); // Un son du plan ne boucle pas.
        var next = await DecodedTrack.OpenAsync(path, fades, token, default, null, display, loop,
            Loudness.Gain(loudness) * CartButtonGain.Linear(gainDb), processing: processing, ducks: ducks)
            .ConfigureAwait(false);
        try
        {
            lock (control)
            {
                token.ThrowIfCancellationRequested();
                if (canPlay?.Invoke() == false)
                    throw new OperationCanceledException();
                if (!CanStartMedia(display?.MediaId))
                    throw new InvalidOperationException("The media is outside its broadcast dates.");
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!commands.TryEnqueue(new EngineCommand(CommandKind.ReplaceWithFade, next, FadeSettings.Frames(fadeOut))))
                    throw new InvalidOperationException("Audio command queue full.");
                owned.RemoveAll(item => item.Closed);
                owned.Add(next);
            }
        }
        catch
        {
            await next.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Stop with a release ramp. A zero duration, or a lane that is not rendering, behaves as <see cref="TryStop"/>.</summary>
    public bool TryFadeStop(TimeSpan fade) => Send(CommandKind.FadeStop, FadeSettings.Frames(fade));

    public bool TryPlay() => Send(CommandKind.Play);
    public bool TryPause() => Send(CommandKind.Pause);
    public bool TryStop() => Send(CommandKind.Stop);

    private bool Send(CommandKind kind, long frames = 0)
    {
        lock (control)
            return !disposed && commands.TryEnqueue(new EngineCommand(kind, null, frames));
    }

    // WASAPI calls this on its dedicated thread. Always return a full block,
    // including silence while paused, starved or between tracks.
    public int Read(Span<byte> buffer)
    {
        ApplyCommands();
        Render(buffer);
        return buffer.Length;
    }

    internal void ApplyCommands()
    {
        for (int pending = commands.Pending; pending > 0; pending--)
            Apply(commands.Dequeue());
    }

    internal bool Render(Span<byte> buffer, PlaybackStarts? starts = null, PlayerId id = default,
        IClock? clock = null, TimeProvider? time = null)
    {
        int bytes = 0;
        FlushEnd(starts);
        bool failed = track?.Failed == true;
        if (failed)
        {
            ClosePassage();
            transition.Reset();
            state = PlayerState.Empty;
        }
        if (ramping && state is PlayerState.Playing or PlayerState.Ending)
            StepRamp(buffer.Length / WaveFormat.BlockAlign);
        double speed = RenderSpeed;
        bool corrected = masterTempo;
        // Un titre chargé pas encore parti refait son début décodé si la vitesse choisie avant le départ a changé.
        if (state == PlayerState.Loaded && frames == 0)
            track?.Prime(corrected ? speed : 1);
        else
            track?.SetCorrection(corrected ? speed : 1);
        if (state is PlayerState.Playing or PlayerState.Ending && track?.Buffer is { } pcm)
        {
            long first = frames;
            int aligned = buffer.Length - buffer.Length % WaveFormat.BlockAlign;
            var output = MemoryMarshal.Cast<byte, float>(buffer[..aligned]);
            int samples;
            bool supplied = true;
            bool ended;
            bool starved;
            if (!varispeed.Active && speed == 1)
            {
                int limit = (int)Math.Min(output.Length / 2, Math.Max(0, transition.RenderLimit - frames));
                samples = pcm.Read(output[..(2 * limit)]);
                supplied = transition.Apply(track, frames, output[..samples]);
                frames += samples / 2;
                if (samples >= 2)
                    (lastLeft, lastRight) = (output[samples - 2], output[samples - 1]);
                ended = pcm.Drained || frames >= transition.RenderLimit;
                starved = samples < 2 * limit && !pcm.Complete;
            }
            else
            {
                if (!varispeed.Active)
                    varispeed.Begin(frames, lastLeft, lastRight, frames == 0 ? speed : 1);
                samples = varispeed.Render(output, speed, ref frames, StopAt(pcm), pcm, transition, track,
                    ref supplied, out bool empty);
                ended = frames >= StopAt(pcm);
                starved = empty && !pcm.Complete;
            }
            if (starting && samples > 0)
            {
                startOrder = Interlocked.Increment(ref playbackOrder);
                starting = false;
                if (first == 0 && passage == 0 && starts is not null && track.Display is { } display)
                {
                    passage = startOrder;
                    starts.Record(new(id, display, clock?.UtcNow ?? time!.GetUtcNow(), track.RundownId) { Passage = passage });
                }
            }
            if (passage != 0)
                heard += samples / 2;
            bytes = samples * sizeof(float);
            if (ended)
            {
                if (!transition.HasNaturalTail)
                    transition.Reset();
                state = PlayerState.Played;
                ClosePassage();
            }
            else if (pcm.Complete)
                state = PlayerState.Ending;
            if (!supplied || starved)
                underruns++;
        }

        bool audible = bytes > 0;
        buffer[bytes..].Clear();
        if (state == PlayerState.Played && transition.HasNaturalTail)
        {
            audible = true;
            int tailBytes = buffer.Length - bytes;
            transition.RenderTail(MemoryMarshal.Cast<byte, float>(buffer.Slice(bytes,
                tailBytes - tailBytes % WaveFormat.BlockAlign)));
        }
        if (bassSwap.Active)
            bassSwap.Process(MemoryMarshal.Cast<byte, float>(buffer[..(buffer.Length - buffer.Length % WaveFormat.BlockAlign)]));
        if (audible)
            Levels.Add(MemoryMarshal.Cast<byte, float>(buffer[..(buffer.Length - buffer.Length % WaveFormat.BlockAlign)]));
        FlushEnd(starts); // Avant l'instantané : qui voit un autre passage trouve déjà la fin du précédent.
        Interlocked.Increment(ref version);
        snapshot = new(state, frames, track?.Duration ?? TimeSpan.Zero, underruns, failed)
        {
            Display = track?.Display,
            IntroLength = track?.IntroLength,
            CanLoopIntro = track is { CanLoopIntro: true, IntroLength: { } intro } && frames < FadeSettings.Frames(intro),
            MicLoop = track?.MicLoop == true,
            StartOrder = startOrder,
            Passage = passage,
            Heard = heard,
            Speed = speed,
            MasterTempo = corrected && track?.CanCorrectPitch == true
        };
        Volatile.Write(ref version, unchecked(version + 1));
        return audible;
    }

    private void ClosePassage()
    {
        if (passage != 0)
            closed = new(passage, heard);
        passage = heard = 0;
    }

    private void FlushEnd(PlaybackStarts? starts)
    {
        if (closed is { } end)
            starts?.RecordEnd(end);
        closed = null;
    }

    // Vitesse tenue pendant le fondu, puis rampe linéaire vers 1 ; un geste de l'animateur l'arrête là où elle est.
    private void StepRamp(int blockFrames)
    {
        if (Interlocked.Read(ref speedGestures) != rampGesture)
        {
            ramping = false;
            return;
        }
        if (rampHold > 0)
        {
            rampHold -= blockFrames;
            return;
        }
        double speed = Volatile.Read(ref requestedSpeed);
        double step = rampStep * blockFrames;
        speed = speed > 1 ? Math.Max(1, speed - step) : Math.Min(1, speed + step);
        Volatile.Write(ref requestedSpeed, speed);
        ramping = speed != 1;
    }

    /// <summary>
    /// Thread du rendu, enchaînement calé (AUD-18) : le titre entrant part à <paramref name="speed"/> (non arrondie, pour
    /// garder la phase), la tient <paramref name="hold"/> trames de sortie puis revient à 1 à <paramref name="returnRate"/>
    /// par seconde.
    /// </summary>
    internal void StartMatched(DecodedTrack next, long attack, double speed, long hold, double returnRate)
    {
        StartRundown(next, 0, false, attack);
        Volatile.Write(ref requestedSpeed, Math.Clamp(speed, Varispeed.Minimum, Varispeed.Maximum));
        rampGesture = Interlocked.Read(ref speedGestures);
        rampHold = hold;
        rampStep = returnRate / SampleRate;
        ramping = Volatile.Read(ref requestedSpeed) != 1;
    }

    /// <summary>
    /// Thread du rendu, enchaînement calé : échange des basses (AUD-18). <paramref name="incoming"/> : ce lecteur part
    /// sans ses basses et les retrouve ; sinon il les perd. Positions en trames de sortie depuis le départ du fondu.
    /// </summary>
    internal void StartBassSwap(bool incoming, double cutoff, long start, long length, long fade) =>
        bassSwap.Configure(incoming, cutoff, start, length, fade);

    /// <summary>Vitesse corrigée par le décodeur d'un titre qui partira sur ce lecteur (master tempo, AUD-19).</summary>
    internal double PrimeSpeed(double speed) => MasterTempoByDefault ? speed : 1;

    /// <summary>Thread du rendu : le sortant d'un enchaînement calé garde sa vitesse, pour ne pas perdre la phase.</summary>
    internal void HoldSpeed() => ramping = false;

    // Le varispeed s'arrête à la fin du titre ou d'un fondu de sortie, comme le rendu direct.
    private long StopAt(PcmBuffer pcm) =>
        Math.Min(transition.RenderLimit, pcm.Complete ? pcm.WrittenFrames : long.MaxValue);

    /// <summary>Trames de sortie pour avancer de <paramref name="trackFrames"/> trames du titre à la vitesse demandée.</summary>
    internal long OutputFrames(long trackFrames)
    {
        double speed = RenderSpeed;
        return speed == 1 || trackFrames <= 0 ? trackFrames : (long)Math.Ceiling(trackFrames / speed);
    }

    // Le verrou se lit sur le titre du rendu : un réglage demandé juste avant son départ ne passe pas non plus.
    internal double RenderSpeed => IsPlanSound(track?.Display) ? 1 : Volatile.Read(ref requestedSpeed);

    internal bool BassSwapActive => bassSwap.Active;

    internal bool IsCurrent(DecodedTrack candidate) => ReferenceEquals(track, candidate);
    internal PlayerState RenderState => state;

    /// <summary>Thread du rendu : ce lecteur joue une case qui atténue les autres (CW-13).</summary>
    internal bool RenderDucks => IsRendering && track?.Ducks == true;
    internal long RenderPosition => frames;
    internal bool IsRundownTail { get; private set; }

    internal void StartRundown(DecodedTrack next, long? overlap, bool natural, long attack)
    {
        transition.Start(track, frames, next, IsRendering, overlap, natural);
        BeginTrack(next);
        if (attack > 0)
            transition.SetAttack(attack);
    }

    /// <summary>Heure dure (CON-14) : l'entrant part à plein niveau pendant que ce lecteur éteint ce qu'il jouait.</summary>
    internal void StartFixed(DecodedTrack next, long release)
    {
        transition.Start(track, frames, next, IsRendering, release, false, hardStart: true);
        BeginTrack(next);
    }

    internal void EndRundown(RundownTransition kind, long overlap, FadeSettings fades)
    {
        IsRundownTail = true;
        if (!IsRendering || kind == RundownTransition.Auto)
            return;
        if (kind == RundownTransition.Fade && overlap > 0)
        {
            transition.SetRelease(frames, overlap, fades);
            varispeed.ApplyRelease(transition, frames);
        }
        else
        {
            transition.Reset();
            state = PlayerState.Played;
            ClosePassage();
        }
    }

    private bool IsRendering => state is PlayerState.Playing or PlayerState.Ending;

    private void BeginTrack(DecodedTrack next)
    {
        ClosePassage();
        track = next;
        IntroHold.Manual = false;
        NewPassage();
        state = PlayerState.Playing;
        frames = underruns = 0;
        startOrder = 0;
        starting = true;
        IsRundownTail = false;
    }

    private void Apply(EngineCommand command)
    {
        switch (command.Kind)
        {
            case CommandKind.PlayPreview:
            case CommandKind.Load:
            case CommandKind.Unload:
                ClosePassage();
                transition.Reset();
                IsRundownTail = false;
                track?.Retire();
                track = command.Track;
                IntroHold.Manual = false;
                NewPassage();
                state = command.Kind switch
                {
                    CommandKind.PlayPreview => PlayerState.Playing,
                    CommandKind.Load => PlayerState.Loaded,
                    _ => PlayerState.Empty
                };
                frames = underruns = 0;
                startOrder = 0;
                starting = command.Kind == CommandKind.PlayPreview;
                break;
            case CommandKind.StartNext or CommandKind.ReplaceWithFade when !CanStartMedia(command.Track?.Display?.MediaId):
                command.Track?.Retire();
                break;
            case CommandKind.StartNext:
                var next = command.Track!;
                transition.Start(track, frames, next, IsRendering);
                BeginTrack(next);
                break;
            case CommandKind.Play when track != null && CanStartMedia(track.Display?.MediaId):
                if (state == PlayerState.Played)
                    Reset();
                if (state is not (PlayerState.Playing or PlayerState.Ending))
                    starting = true;
                state = PlayerState.Playing;
                break;
            case CommandKind.Pause when state is PlayerState.Playing or PlayerState.Ending:
                state = PlayerState.Paused;
                break;
            case CommandKind.Pause when state == PlayerState.Played:
                transition.Reset();
                break;
            case CommandKind.ReplaceWithFade:
                var incoming = command.Track!;
                transition.Start(track, frames, incoming, IsRendering, command.Frames, false, hardStart: true);
                BeginTrack(incoming);
                break;
            case CommandKind.FadeStop when track != null && IsRendering && command.Frames > 0:
                if (!transition.IsReleasing)
                {
                    transition.SetRelease(frames, command.Frames, DefaultFades);
                    varispeed.ApplyRelease(transition, frames);
                }
                break;
            case CommandKind.FadeStop when track != null:
            case CommandKind.Stop when track != null:
                Reset();
                state = PlayerState.Loaded;
                break;
        }
    }

    // Chaque titre repart à sa vitesse d'origine (AUD-16 : la vitesse vaut pour le passage en cours).
    private void NewPassage()
    {
        masterTempo = MasterTempoByDefault;
        bassSwap.Reset();
        varispeed.Reset();
        Volatile.Write(ref requestedSpeed, 1);
        ramping = false;
        lastLeft = lastRight = 0;
    }

    private void Reset()
    {
        ClosePassage();
        transition.Reset();
        bassSwap.Reset();
        varispeed.Reset();
        lastLeft = lastRight = 0;
        if (frames > 0)
            track?.Rewind();
        frames = 0;
        startOrder = 0;
        starting = false;
    }

    public ValueTask DisposeAsync()
    {
        DecodedTrack[] previous;
        lock (control)
        {
            disposed = true;
            previous = [.. DetachAll(), .. rundownOwned];
            rundownOwned.Clear();
        }
        return CloseAsync(previous);
    }
}

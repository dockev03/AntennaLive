using AntennaLive.Core;

namespace AntennaLive.Audio;

public sealed class RundownAudio
{
    private int status;
    internal DecodedTrack Track { get; }
    public PlayerId Deck { get; }
    public TimeSpan Duration => Track.Duration;
    public TimeSpan? Segue => Track.SegueOffset;
    public TimeSpan Crossfade => Track.Fades.Crossfade;
    public PlaybackDisplay? TrackDisplay => Track.Display;
    public bool Failed => Track.Failed;
    public bool Started => Volatile.Read(ref status) == 1;

    internal RundownAudio(PlayerId deck, DecodedTrack track) => (Deck, Track) = (deck, track);

    internal bool TryStart() => Interlocked.CompareExchange(ref status, 1, 0) == 0;

    public void Cancel()
    {
        if (Interlocked.CompareExchange(ref status, 2, 0) == 0)
            Track.Retire();
    }

    internal bool Ready => Volatile.Read(ref status) == 0 && !Failed;

    private long beatMixTicks = -1;

    /// <summary>
    /// Départ calé sur le temps (AUD-18) prévu par le moteur, en temps du titre précédent ; <c>null</c> si ce titre partira
    /// au fondu classique. L'interface s'en sert pour ses heures estimées.
    /// </summary>
    public TimeSpan? BeatMixStart => Volatile.Read(ref beatMixTicks) is var ticks and >= 0 ? TimeSpan.FromTicks(ticks) : null;

    private int beatMixOutcome = -1;

    /// <summary>Calage du dernier départ prévu (calé, ou raison du repli) ; <c>null</c> hors fondu évalué par le moteur.</summary>
    public Core.BeatMixOutcome? BeatMixOutcome =>
        Volatile.Read(ref beatMixOutcome) is var outcome and >= 0 ? (Core.BeatMixOutcome)outcome : null;

    internal void SetBeatMix(BeatMixPlan plan)
    {
        Volatile.Write(ref beatMixTicks, plan.Matched ? Math.Max(0, plan.Start.Ticks) : -1);
        Volatile.Write(ref beatMixOutcome, (int)plan.Outcome);
    }
}

public sealed record RundownLaunch(RundownAudio? Current, RundownAudio Next, RundownTransition Transition,
    bool ExplicitStart)
{
    public RundownLaunch? Following { get; init; }
}

/// <summary>Départ à heure fixe (CON-14). L'échéance est sur l'horloge monotone : le rendu la tient sans l'interface.</summary>
internal sealed record FixedLaunch(RundownAudio? Current, RundownAudio Next, long DueTimestamp);

// Called only by the active render device. The control side publishes whole launch requests.
internal sealed class RundownPlayback(Player[] players, PlaybackValidity validity)
{
    private RundownLaunch? requested;
    private RundownLaunch? immediate;
    private FixedLaunch? fixedLaunch;
    // Render thread only: the last fixed start still waiting for the control side to chain from it.
    private RundownAudio? fixedStart;
    private BeatMixSettings beatMix = BeatMixSettings.Default;

    /// <summary>Enchaînement calé sur le temps (AUD-18), lu à chaque bloc.</summary>
    public BeatMixSettings BeatMixSettings
    {
        get => Volatile.Read(ref beatMix);
        set => Volatile.Write(ref beatMix, value ?? throw new ArgumentNullException(nameof(value)));
    }

    /// <summary>Durée de sortie de ce qu'une heure dure coupe : assez courte pour l'heure, assez longue pour éviter un clic.</summary>
    /// <summary>Le début décodé du suivant se refait seulement s'il reste plus d'une seconde avant son départ.</summary>
    private const long PrimeLead = Player.SampleRate;

    private static readonly long FixedRelease = FadeSettings.Frames(TimeSpan.FromMilliseconds(300));

    public void PublishFixed(FixedLaunch? launch) => Volatile.Write(ref fixedLaunch, launch);

    /// <summary>Trames avant l'heure fixe, zéro si elle est passée, <see cref="long.MaxValue"/> s'il n'y en a pas.</summary>
    public long FramesToFixed(TimeProvider time)
    {
        if (Volatile.Read(ref fixedLaunch) is not { } launch || !launch.Next.Ready)
            return long.MaxValue;
        long left = launch.DueTimestamp - time.GetTimestamp();
        var delay = TimeSpan.FromSeconds(Math.Max(0, (double)left / time.TimestampFrequency));
        if (!validity.Allows(launch.Next.TrackDisplay?.MediaId, delay))
            return long.MaxValue;
        return left <= 0 ? 0 : (long)Math.Round((double)left / time.TimestampFrequency * Player.SampleRate);
    }

    /// <summary>Coupe les deux lecteurs du conducteur et lance l'élément calé. Un titre mis en pause retient le départ.</summary>
    public void StartFixed()
    {
        if (Volatile.Read(ref fixedLaunch) is not { } launch ||
            (launch.Current is { } current && players[(int)current.Deck] is { RenderState: PlayerState.Paused } paused &&
                paused.IsCurrent(current.Track)) ||
            !validity.Allows(launch.Next.TrackDisplay?.MediaId) || !launch.Next.TryStart())
            return;
        var target = players[(int)launch.Next.Deck];
        for (int i = 0; i <= (int)PlayerId.DeckB; i++)
        {
            if (!ReferenceEquals(players[i], target))
                players[i].EndRundown(RundownTransition.Fade, FixedRelease, launch.Next.Track.Fades);
        }
        target.StartFixed(launch.Next.Track, FixedRelease);
        fixedStart = launch.Next;
    }

    public void Publish(RundownLaunch? launch) => Volatile.Write(ref requested, launch);

    /// <summary>Départ demandé hors de l'UI (X32-02). Le prochain bloc l'évalue une seule fois : refusé, il est perdu.</summary>
    public void PublishImmediate(RundownLaunch? launch) => Volatile.Write(ref immediate, launch);

    public void StartImmediate()
    {
        if (Interlocked.Exchange(ref immediate, null) is { ExplicitStart: true } launch)
            Evaluate(launch, 0);
    }

    public RundownLaunch? Request => Volatile.Read(ref requested);

    public int LimitFrames(ref RundownLaunch? launch, int frames)
    {
        while (launch is not null)
        {
            if (!launch.Next.Started)
            {
                int limit = Evaluate(launch, frames);
                if (!launch.Next.Started)
                    return limit;
            }
            launch = launch.Following;
        }
        return frames;
    }

    private int Evaluate(RundownLaunch launch, int frames)
    {
        if (!launch.Next.Ready || !validity.Allows(launch.Next.TrackDisplay?.MediaId) || IsOutdated(launch))
            return frames;

        var target = players[(int)launch.Next.Deck];
        var current = launch.Current;
        if (current is null)
        {
            if (launch.ExplicitStart && IsIdle(players[0]) && IsIdle(players[1]))
                Start(launch.Next, target, 0, false, 0);
            return frames;
        }

        var source = players[(int)current.Deck];
        if (!source.IsCurrent(current.Track) || current.Failed ||
            (!ReferenceEquals(source, target) && !IsIdle(target) && !target.IsRundownTail))
            return frames;

        var state = source.RenderState;
        if (state is PlayerState.Paused or PlayerState.Empty ||
            (state == PlayerState.Loaded && !launch.ExplicitStart))
            return frames;

        long length = current.Track.Length;
        long position = source.RenderPosition;
        var next = launch.Next;
        double speed = source.RenderSpeed;
        BeatMixPlan? plan = null;
        if (!launch.ExplicitStart && state != PlayerState.Played)
        {
            // Fondu et durée du suivant comptés en temps réel, rapportés au temps du titre en cours (AUD-16).
            var trigger = RundownTiming.NextOffset(launch.Transition, Time(length), current.Segue,
                next.Crossfade * speed, Time(next.Track.Length) * speed);
            if (launch.Transition == RundownTransition.Fade && !ReferenceEquals(source, target))
            {
                // Enchaînement calé (AUD-18) : un départ plus tôt, sur un temps ; repli sur le fondu classique sinon.
                plan = BeatMix.Plan(BeatMixSettings, current.Track.BeatTrack, Time(position), speed, trigger,
                    next.Track.BeatTrack, next.Crossfade);
                next.SetBeatMix(plan.Value);
                if (plan.Value.Matched)
                    trigger = plan.Value.Start;
            }
            // Positions en trames du titre ; le bloc se découpe en trames de sortie, à la vitesse du lecteur (AUD-16).
            long distance = source.OutputFrames(FadeSettings.Frames(trigger) - position);
            // Master tempo (AUD-19) : le début du suivant se décode déjà corrigé pour sa vitesse de départ, tant qu'il reste
            // le temps de le refaire.
            if (distance > PrimeLead)
                next.Track.Prime(target.PrimeSpeed(plan is { Matched: true } primed ? primed.Speed : 1));
            if (distance > 0)
                return (int)Math.Min(frames, distance);
        }

        long remaining = state == PlayerState.Played ? 0 : Math.Max(0, length - position);
        long overlap = launch.Transition switch
        {
            RundownTransition.Fade => FadeSettings.Frames(
                RundownTiming.Overlap(Time(remaining) / speed, Time(next.Track.Length), next.Crossfade)),
            RundownTransition.Auto => remaining,
            _ => 0
        };
        bool sameDeck = ReferenceEquals(source, target);
        if (plan is { Matched: true } matched)
        {
            if (!next.TryStart())
                return frames;
            // Le fondu dure le temps réel prévu ; l'entrant le compte en trames de son titre, à sa vitesse de départ.
            long fade = FadeSettings.Frames(matched.Fade);
            var settings = BeatMixSettings;
            target.StartMatched(next.Track, (long)Math.Round(fade * matched.Speed), matched.Speed, fade,
                settings.ReturnRate);
            fixedStart = null;
            source.HoldSpeed();
            source.EndRundown(launch.Transition, (long)Math.Round(fade * speed), next.Track.Fades);
            if (BeatMix.BassSwap(settings, matched) is { } swap)
            {
                long swapStart = FadeSettings.Frames(swap.Start);
                long swapLength = FadeSettings.Frames(swap.Length);
                target.StartBassSwap(true, settings.BassCutoff, swapStart, swapLength, fade);
                source.StartBassSwap(false, settings.BassCutoff, swapStart, swapLength, fade);
            }
            return frames;
        }
        bool started = sameDeck
            ? Start(next, target, overlap, launch.Transition == RundownTransition.Auto, 0)
            : Start(next, target, 0, false, launch.Transition == RundownTransition.Fade ? overlap : 0);
        // Le fondu dure le même temps réel des deux côtés : le sortant le compte en trames de son titre.
        if (started && !sameDeck)
            source.EndRundown(launch.Transition, (long)Math.Round(overlap * speed), next.Track.Fades);
        return frames;
    }

    // A launch prepared before the fixed start would bring back a skipped track as soon as a deck frees up.
    private bool IsOutdated(RundownLaunch launch) => fixedStart is { } started && launch.Current is { } current &&
        !ReferenceEquals(current, started) && players[(int)started.Deck].IsCurrent(started.Track);

    private static TimeSpan Time(long frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate);

    private static bool IsIdle(Player player) => player.RenderState is PlayerState.Empty or PlayerState.Played or PlayerState.Loaded;

    private bool Start(RundownAudio next, Player target, long overlap, bool natural, long attack)
    {
        if (!next.TryStart())
            return false;
        target.StartRundown(next.Track, overlap, natural, attack);
        fixedStart = null;
        return true;
    }
}

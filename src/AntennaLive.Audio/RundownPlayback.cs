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
}

public sealed record RundownLaunch(RundownAudio? Current, RundownAudio Next, RundownTransition Transition,
    bool ExplicitStart)
{
    public RundownLaunch? Following { get; init; }
}

// Called only by the active render device. The control side publishes whole launch requests.
internal sealed class RundownPlayback(Player[] players)
{
    private RundownLaunch? requested;
    private RundownLaunch? immediate;

    public void Publish(RundownLaunch? launch) => Volatile.Write(ref requested, launch);

    /// <summary>Départ demandé hors de l'UI (X32-02). Le prochain bloc l'évalue une seule fois : refusé, il est perdu.</summary>
    public void PublishImmediate(RundownLaunch? launch) => Volatile.Write(ref immediate, launch);

    public void StartImmediate(bool stereoOnly)
    {
        if (Interlocked.Exchange(ref immediate, null) is { ExplicitStart: true } launch)
            Evaluate(launch, 0, stereoOnly);
    }

    public RundownLaunch? Request => Volatile.Read(ref requested);

    public int LimitFrames(ref RundownLaunch? launch, int frames, bool stereoOnly)
    {
        while (launch is not null)
        {
            if (!launch.Next.Started)
            {
                int limit = Evaluate(launch, frames, stereoOnly);
                if (!launch.Next.Started)
                    return limit;
            }
            launch = launch.Following;
        }
        return frames;
    }

    private int Evaluate(RundownLaunch launch, int frames, bool stereoOnly)
    {
        if (!launch.Next.Ready || (stereoOnly && launch.Next.Deck != PlayerId.DeckA))
            return frames;

        var target = players[(int)launch.Next.Deck];
        var current = launch.Current;
        if (current is null)
        {
            if (launch.ExplicitStart && IsIdle(players[0]) && (stereoOnly || IsIdle(players[1])))
                Start(launch.Next, target, 0, false, 0);
            return frames;
        }

        if (stereoOnly && current.Deck != PlayerId.DeckA)
            return frames;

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
        if (!launch.ExplicitStart && state != PlayerState.Played)
        {
            var trigger = RundownTiming.NextOffset(launch.Transition, Time(length), current.Segue,
                next.Crossfade, Time(next.Track.Length));
            long distance = FadeSettings.Frames(trigger) - position;
            if (distance > 0)
                return (int)Math.Min(frames, distance);
        }

        long remaining = state == PlayerState.Played ? 0 : Math.Max(0, length - position);
        long overlap = launch.Transition switch
        {
            RundownTransition.Fade => FadeSettings.Frames(
                RundownTiming.Overlap(Time(remaining), Time(next.Track.Length), next.Crossfade)),
            RundownTransition.Auto => remaining,
            _ => 0
        };
        bool sameDeck = ReferenceEquals(source, target);
        bool started = sameDeck
            ? Start(next, target, overlap, launch.Transition == RundownTransition.Auto, 0)
            : Start(next, target, 0, false, launch.Transition == RundownTransition.Fade ? overlap : 0);
        if (started && !sameDeck)
            source.EndRundown(launch.Transition, overlap, next.Track.Fades);
        return frames;
    }

    private static TimeSpan Time(long frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate);

    private static bool IsIdle(Player player) => player.RenderState is PlayerState.Empty or PlayerState.Played or PlayerState.Loaded;

    private static bool Start(RundownAudio next, Player target, long overlap, bool natural, long attack)
    {
        if (!next.TryStart())
            return false;
        target.StartRundown(next.Track, overlap, natural, attack);
        return true;
    }
}

using AntennaLive.Core;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.App;

/// <summary>
/// Construit l'état publié vers OnAir-Desk (OAD-02, OAD-03) à partir du conducteur. Fonction pure, appelée sur le thread
/// de l'interface, jamais depuis le rendu audio.
/// </summary>
internal static class StudioStateBuilder
{
    /// <param name="held">Une ligne Stop ou Micro sépare les deux titres : le titre en cours ira jusqu'à sa fin.</param>
    /// <param name="cutAt">Heure dure à laquelle le suivant coupera le titre en cours (CON-14).</param>
    public static StudioState Build(RundownRow? current, RundownRow? next, TimeSpan crossfade, MicState mic, bool held = false,
        DateTimeOffset? cutAt = null, StudioPlayback? playback = null, bool live = false) =>
        new(current is null ? null : Map(current,
                Cut(current, held ? current.Duration : MixDuration(current, next, crossfade), cutAt), current.StartedAt, playback),
            next is null ? null : Map(next, next.Duration, null),
            mic switch { MicState.Open => true, MicState.Closed => false, _ => null }, live);

    private static TimeSpan Cut(RundownRow current, TimeSpan duration, DateTimeOffset? cutAt) =>
        cutAt - current.StartedAt is { } left && left > TimeSpan.Zero && left < duration ? left : duration;

    /// <summary>Durée jusqu'au départ du suivant : le point de mix, comme dans l'estimation des heures du conducteur.</summary>
    private static TimeSpan MixDuration(RundownRow current, RundownRow? next, TimeSpan crossfade) =>
        next is null
            ? current.Duration
            : RundownTiming.NextOffset(current.Transition, current.Duration, current.Segue,
                next.Audio?.Crossfade ?? crossfade, next.Duration);

    private static StudioTrack Map(RundownRow row, TimeSpan duration, DateTimeOffset? started, StudioPlayback? playback = null) =>
        new(row.Display.Title, row.Display.Artist, duration, started, row.Intro, row.Outro)
        {
            Playback = playback,
            OnAirDesk = started is null ? null : row.Display.OnAirDesk
        };
}

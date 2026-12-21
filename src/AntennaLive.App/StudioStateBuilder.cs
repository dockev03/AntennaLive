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
    /// <param name="speed">
    /// Vitesse du lecteur du titre en cours (AUD-16) : durée, intro et fin sont envoyées en temps réel, comme la position
    /// de <paramref name="playback"/>. Le contrat d'OnAir-Desk ne change pas.
    /// </param>
    public static StudioState Build(RundownRow? current, RundownRow? next, TimeSpan crossfade, MicState mic, bool held = false,
        DateTimeOffset? cutAt = null, StudioPlayback? playback = null, bool live = false, double speed = 1) =>
        new(current is null ? null : Map(current,
                Cut(current, (held ? current.Duration : MixDuration(current, next, crossfade, speed)) / Rate(speed), cutAt),
                current.StartedAt, playback, Rate(speed)),
            next is null ? null : Map(next, next.Duration, null),
            mic switch { MicState.Open => true, MicState.Closed => false, _ => null }, live);

    private static TimeSpan Cut(RundownRow current, TimeSpan duration, DateTimeOffset? cutAt) =>
        cutAt - current.StartedAt is { } left && left > TimeSpan.Zero && left < duration ? left : duration;

    /// <summary>Durée jusqu'au départ du suivant : le point de mix, calé ou classique, comme dans l'estimation des heures du conducteur.</summary>
    /// <remarks>Comme le moteur : le fondu et la durée du suivant, en temps réel, rapportés au temps du titre.</remarks>
    private static TimeSpan MixDuration(RundownRow current, RundownRow? next, TimeSpan crossfade, double speed) =>
        next is null
            ? current.Duration
            : current.Transition == RundownTransition.Fade && next.Audio?.BeatMixStart is { } start && start < current.Duration
            ? start // Départ calé sur le temps (AUD-18) prévu par le moteur.
            : RundownTiming.NextOffset(current.Transition, current.Duration, current.Segue,
                (next.Audio?.Crossfade ?? crossfade) * Rate(speed), next.Duration * Rate(speed));

    private static double Rate(double speed) => speed > 0 ? speed : 1;

    private static StudioTrack Map(RundownRow row, TimeSpan duration, DateTimeOffset? started, StudioPlayback? playback = null,
        double speed = 1) =>
        new(row.Display.Title, row.Display.Artist, duration, started, row.Intro / speed, row.Outro / speed)
        {
            Playback = playback,
            OnAirDesk = started is null ? null : row.Display.OnAirDesk
        };
}

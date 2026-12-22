using AntennaLive.Core;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.Tools.FakeStudio;

/// <summary>Titre du faux direct ; <see cref="Origin"/> désigne la ligne d'un conducteur OnAir-Desk importé.</summary>
public sealed record SimulatedTrack(string Title, string Artist, TimeSpan Duration, TimeSpan? Intro = null,
    TimeSpan? Outro = null, OnAirDeskOrigin? Origin = null);

/// <summary>Faux direct (OAD-15) : une liste de titres qui avance avec le temps, la prise d'antenne et le micro.</summary>
public sealed class SimulatedBroadcast(TimeProvider time)
{
    private IReadOnlyList<SimulatedTrack> tracks = Demo;
    private int index;
    private bool playing;
    private bool paused;
    private TimeSpan anchor;
    private long anchorTimestamp;

    public static IReadOnlyList<SimulatedTrack> Demo { get; } =
    [
        new("Jingle antenne", "", TimeSpan.FromSeconds(12)),
        new("Titre de test A", "Artiste Simulé", TimeSpan.FromSeconds(180), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(8)),
        new("Titre de test B", "Groupe Fictif", TimeSpan.FromSeconds(200), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)),
    ];

    public bool Live { get; set; }
    public bool MicrophoneOpen { get; set; }
    public bool Paused => paused;

    /// <summary>Titre lancé : une fois par passage, avec son heure de début.</summary>
    public event Action<SimulatedTrack, DateTimeOffset>? Started;

    public SimulatedTrack? Current => playing ? tracks[index] : null;

    public TimeSpan Position => !playing ? TimeSpan.Zero
        : paused ? anchor : anchor + time.GetElapsedTime(anchorTimestamp);

    public void Load(IReadOnlyList<SimulatedTrack> list)
    {
        Stop();
        tracks = list.Count > 0 ? list : Demo;
    }

    public void Stop()
    {
        playing = paused = false;
        index = 0;
    }

    /// <summary>Lance le premier titre, puis les suivants en boucle.</summary>
    public void Next()
    {
        if (playing)
            index = (index + 1) % tracks.Count;
        playing = true;
        paused = false;
        Move(TimeSpan.Zero);
        Started?.Invoke(tracks[index], time.GetUtcNow());
    }

    public void Pause()
    {
        if (!playing || paused)
            return;
        anchor = Position;
        paused = true;
    }

    public void Resume()
    {
        if (!paused)
            return;
        paused = false;
        Move(anchor);
    }

    public void Seek(TimeSpan offset)
    {
        if (Current is not { } track)
            return;
        var target = Position + offset;
        Move(target < TimeSpan.Zero ? TimeSpan.Zero : target > track.Duration ? track.Duration : target);
    }

    /// <summary>Enchaîne le titre suivant à la fin du titre en cours. Vrai si le titre a changé.</summary>
    public bool Advance()
    {
        if (Current is not { } track || paused || Position < track.Duration)
            return false;
        Next();
        return true;
    }

    public StudioState Snapshot()
    {
        var position = Position;
        var current = Current is { } track
            ? Studio(track, time.GetUtcNow() - position) with
            {
                Playback = new StudioPlayback(position, time.GetTimestamp(), paused)
            }
            : null;
        var next = tracks[playing ? (index + 1) % tracks.Count : 0];
        return new(current, Studio(next, null), MicrophoneOpen, Live);
    }

    private static StudioTrack Studio(SimulatedTrack track, DateTimeOffset? started) =>
        new(track.Title, track.Artist, track.Duration, started, track.Intro, track.Outro) { OnAirDesk = track.Origin };

    private void Move(TimeSpan position)
    {
        anchor = position;
        anchorTimestamp = time.GetTimestamp();
    }
}

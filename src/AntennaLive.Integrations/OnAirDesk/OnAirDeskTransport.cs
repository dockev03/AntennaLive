namespace AntennaLive.Integrations.OnAirDesk;

public sealed record StudioTrack(string Title, string? Artist, TimeSpan Duration, DateTimeOffset? Started,
    TimeSpan? Intro, TimeSpan? Outro)
{
    public StudioPlayback? Playback { get; init; }
}

public readonly record struct StudioPlayback(TimeSpan Position, long Timestamp, bool Paused)
{
    public TimeSpan PositionAt(TimeProvider time, long timestamp) =>
        !Paused && timestamp > Timestamp ? Position + time.GetElapsedTime(Timestamp, timestamp) : Position;
}

public sealed record StudioState(StudioTrack? Current, StudioTrack? Next, bool? MicrophoneOpen, bool Live = false);

public interface IOnAirDeskTransport
{
    Task<bool> SendAsync(Uri endpoint, string token, StudioState state, CancellationToken cancellationToken);
    Task<bool> ProbeAsync(Uri endpoint, string token, CancellationToken cancellationToken);
}

internal sealed class OnAirDeskSimulator : IOnAirDeskTransport
{
    private StudioState? latest;
    private int online = 1;
    private int sends;
    private int probes;

    public StudioState? Latest => Volatile.Read(ref latest);
    public int Sends => Volatile.Read(ref sends);
    public int Probes => Volatile.Read(ref probes);
    public bool Online { get => Volatile.Read(ref online) != 0; set => Volatile.Write(ref online, value ? 1 : 0); }

    public Task<bool> SendAsync(Uri endpoint, string token, StudioState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Online)
            return Task.FromResult(false);
        Volatile.Write(ref latest, state);
        Interlocked.Increment(ref sends);
        return Task.FromResult(true);
    }

    public Task<bool> ProbeAsync(Uri endpoint, string token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref probes);
        return Task.FromResult(Online);
    }
}

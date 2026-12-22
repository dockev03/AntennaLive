using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Serialization;
using AntennaLive.Core;

namespace AntennaLive.Integrations.OnAirDesk;

public sealed record StudioTrack(string Title, string? Artist, TimeSpan Duration, DateTimeOffset? Started,
    TimeSpan? Intro, TimeSpan? Outro)
{
    public StudioPlayback? Playback { get; init; }
    public OnAirDeskOrigin? OnAirDesk { get; init; }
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

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnAirDeskRundown(
    [property: JsonRequired] string Id, [property: JsonRequired] string Name, [property: JsonRequired] DateOnly? AirDate,
    [property: JsonRequired] DateTimeOffset? TargetEndAt, [property: JsonRequired] IReadOnlyList<OnAirDeskRundownItem> Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnAirDeskRundownItem(
    [property: JsonRequired] string Id, [property: JsonRequired] string Kind, [property: JsonRequired] string Title,
    [property: JsonRequired] string? Artist, [property: JsonRequired] long DurationMs, [property: JsonRequired] bool Cut);

public sealed record OnAirDeskPlay(Guid EventId, string RundownId, string ItemId, DateTimeOffset StartedAt);

public enum OnAirDeskPlayResult { Accepted, UnknownItem, Conflict, Invalid, Retry }

public interface IOnAirDeskRundownTransport
{
    Task<OnAirDeskRundown?> ReadRundownAsync(Uri endpoint, string token, CancellationToken cancellationToken);
    Task<OnAirDeskPlayResult> SendPlayAsync(Uri endpoint, string token, OnAirDeskPlay play, CancellationToken cancellationToken);
}

internal sealed class OnAirDeskSimulator : IOnAirDeskTransport, IOnAirDeskRundownTransport, IOnAirDeskCatalogTransport,
    IOnAirDeskRegieTransport
{
    private StudioState? latest;
    private int online = 1;
    private int sends;
    private int probes;
    private readonly ConcurrentDictionary<Guid, OnAirDeskPlay> plays = new();

    public StudioState? Latest => Volatile.Read(ref latest);
    public int Sends => Volatile.Read(ref sends);
    public int Probes => Volatile.Read(ref probes);
    public bool Online { get => Volatile.Read(ref online) != 0; set => Volatile.Write(ref online, value ? 1 : 0); }
    public OnAirDeskRundown? Rundown { get; set; }
    public IReadOnlyCollection<OnAirDeskPlay> Plays => plays.Values.ToArray();
    public int CatalogVersion { get; set; } = 2;
    public byte[]? Catalog { get; private set; }
    public int CatalogSends { get; private set; }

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

    public Task<OnAirDeskRundown?> ReadRundownAsync(Uri endpoint, string token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Online ? Task.FromResult(Rundown) : throw new HttpRequestException();
    }

    public Task<OnAirDeskPlayResult> SendPlayAsync(Uri endpoint, string token, OnAirDeskPlay play, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(!Online ? OnAirDeskPlayResult.Retry : plays.GetOrAdd(play.EventId, play) == play
            ? OnAirDeskPlayResult.Accepted : OnAirDeskPlayResult.Conflict);
    }

    public OnAirDeskRegie? Regie { get; set; } = new(1, null, true, []);
    public List<string> Seen { get; } = [];
    public OnAirDeskSeenResult SeenResult { get; set; } = OnAirDeskSeenResult.Accepted;

    public Task<OnAirDeskRegie?> ReadRegieAsync(Uri endpoint, string token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Online ? Task.FromResult(Regie) : throw new HttpRequestException();
    }

    public Task<OnAirDeskSeenResult> MarkSeenAsync(Uri endpoint, string token, string messageId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Online)
            throw new HttpRequestException();
        if (SeenResult == OnAirDeskSeenResult.Accepted)
        {
            Seen.Add(messageId);
            if (Regie is { Message: { } message } regie && message.Id == messageId)
                Regie = regie with { Message = message with { Seen = true } };
        }
        return Task.FromResult(SeenResult);
    }

    public Task<(HttpStatusCode Status, int Version)> ReadCatalogVersionAsync(Uri endpoint, string token,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Online ? (HttpStatusCode.OK, CatalogVersion) : (HttpStatusCode.ServiceUnavailable, 0));
    }

    public Task<HttpStatusCode> PublishCatalogAsync(Uri endpoint, string token, ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Online)
            return Task.FromResult(HttpStatusCode.ServiceUnavailable);
        Catalog = body.ToArray();
        CatalogSends++;
        return Task.FromResult(HttpStatusCode.NoContent);
    }
}

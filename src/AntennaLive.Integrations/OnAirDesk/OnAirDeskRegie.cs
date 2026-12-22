using System.Text.Json.Serialization;

namespace AntennaLive.Integrations.OnAirDesk;

/// <summary>État de la régie pour le studio (schéma <c>Regie</c>, OAD-12 et OAD-13).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnAirDeskRegie(
    [property: JsonRequired] int Version, [property: JsonRequired] OnAirDeskRegieMessage? Message,
    [property: JsonRequired] bool SeenAllowed, [property: JsonRequired] IReadOnlyList<OnAirDeskLiner> Liners);

/// <summary>Message affiché : <c>RemainingMs</c> est calculé par le serveur, les horloges des postes pouvant différer.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnAirDeskRegieMessage(
    [property: JsonRequired] string Id, [property: JsonRequired] string Kind, [property: JsonRequired] string Text,
    [property: JsonRequired] bool Urgent, [property: JsonRequired] string? ByName, [property: JsonRequired] DateTimeOffset SentAt,
    [property: JsonRequired] long RemainingMs, [property: JsonRequired] bool Seen);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnAirDeskLiner([property: JsonRequired] string Id, [property: JsonRequired] string Text);

public enum OnAirDeskSeenResult { Accepted, Gone, Disabled, Retry }

public interface IOnAirDeskRegieTransport
{
    /// <summary>Nul : le serveur ne connaît pas la route (version antérieure à 0.17.0). Toute autre erreur lève.</summary>
    Task<OnAirDeskRegie?> ReadRegieAsync(Uri endpoint, string token, CancellationToken cancellationToken);
    Task<OnAirDeskSeenResult> MarkSeenAsync(Uri endpoint, string token, string messageId, CancellationToken cancellationToken);
}

using System.Net;

namespace AntennaLive.Integrations.X32;

public enum X32Status
{
    /// <summary>Intégration coupée dans les réglages.</summary>
    Disabled,
    /// <summary>Premiers essais, aucune réponse pour l'instant.</summary>
    Searching,
    Connected,
    /// <summary>Plus de réponse. Les essais continuent.</summary>
    Offline
}

/// <summary>Le modèle et le firmware sont ceux de la dernière réponse `/info`, absents tant que la console n'a pas répondu.</summary>
public sealed record X32ConsoleState(X32Status Status, IPEndPoint? EndPoint = null, string? Model = null, string? Firmware = null);

/// <summary>Console X32 vue par l'application (X32-01). Jamais appelée depuis le thread audio.</summary>
public interface IX32Console
{
    X32ConsoleState State { get; }

    /// <summary>Levé hors du thread UI, après la mise à jour de <see cref="State"/>.</summary>
    event Action? StateChanged;

    /// <summary>
    /// La liaison vient de s'établir : les valeurs déjà reçues ne sont plus sûres. Levé avant toute nouvelle valeur,
    /// par le même thread de réception que <see cref="ValueReceived"/>, donc dans l'ordre.
    /// </summary>
    event Action? Synchronizing;

    /// <summary>Faders, touches ON et liaisons de tranches (X32-02). Le traitement doit être bref et ne pas lever d'exception.</summary>
    event Action<X32ChannelValue>? ValueReceived;

    /// <summary>Maintient la liaison jusqu'à l'annulation. Sans adresse, la console est recherchée sur le réseau local.</summary>
    Task RunAsync(IPAddress? address, CancellationToken token);
}

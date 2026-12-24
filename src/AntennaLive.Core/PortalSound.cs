namespace AntennaLive.Core;

/// <summary>Son copié du portail et gardé en médiathèque : chronique du plan, ou son libre d'un conducteur (POR-08, POR-10).</summary>
/// <param name="ItemId">Élément du plan ; nul pour un son libre, sans origine.</param>
public sealed record PortalSound(Guid? ItemId, Guid SoundId, int Position, string Kind, string Label, string? Intro,
    DateTimeOffset? DueAt, DateTimeOffset? WindowEnd, DateTimeOffset? ExpiresAt, bool Active, bool Strict = false)
{
    public const string Segment = "segment";
    public const string Fallback = "fallback";
    public const string Free = "free";

    public bool IsChronicle => ItemId is not null;
    public AdBreakOrigin? Origin => ItemId is { } item ? new(item, SoundId, Position) : null;
}

/// <summary>Ce que le moteur sait d'un son du portail : origine à citer, fin de validité, lançable ou non.</summary>
/// <param name="Origin">Nul pour un son libre : ni vitesse bloquée, ni passage envoyé.</param>
public readonly record struct PortalGate(AdBreakOrigin? Origin, DateTimeOffset? Until, bool Active);

namespace AntennaLive.Core;

/// <summary>Type d'un emplacement d'une horloge d'émission (CON-21). Les valeurs sont enregistrées : ne pas les renuméroter.</summary>
public enum ClockSlotKind
{
    Jingle = 0,
    Track = 1,
    Advert = 2,
    /// <summary>Prise de parole prévue (chronique, flash), avec sa durée.</summary>
    Chronicle = 3,
    Stop = 4,
    Note = 5
}

/// <param name="Label">Texte de la ligne : « Jingle de l'émission », « Titre musique »…</param>
/// <param name="CategoryId">Catégorie visée pour un emplacement à remplir ; sert à la génération automatique (CON-22).</param>
public sealed record ClockSlot(ClockSlotKind Kind, string Label, TimeSpan Duration, long? CategoryId = null)
{
    /// <summary>Un emplacement musical est une ligne Note « à choisir » : le titre y est mis à la main, ou par CON-22.</summary>
    public bool IsPlaceholder => Kind is ClockSlotKind.Jingle or ClockSlotKind.Track or ClockSlotKind.Advert;
}

/// <summary>Structure type d'une émission, par exemple une heure : jingle, trois titres, pub, chronique.</summary>
public sealed record ClockTemplate(long Id, string Name, TimeSpan Target, IReadOnlyList<ClockSlot> Slots)
{
    public const int MaxNameLength = 80;
    public const int MaxLabelLength = 80;
    public const int MaxSlots = 200;
    public static readonly TimeSpan MaxTarget = TimeSpan.FromHours(12);

    public TimeSpan Planned => TimeSpan.FromTicks(Slots.Sum(slot => slot.Duration.Ticks));

    /// <summary>Durée visée moins durée planifiée : positive = il reste à remplir, négative = l'horloge déborde.</summary>
    public TimeSpan Gap => Target - Planned;
}

/// <summary>Une ligne du conducteur à créer ; le texte de l'emplacement « à choisir » est complété par l'appelant (texte localisé).</summary>
public sealed record ClockLine(RundownItemKind Kind, ClockSlot Slot, TimeSpan Duration);

/// <summary>Transforme une horloge en lignes de conducteur (CON-21). Fonctions pures, hors antenne.</summary>
public static class ClockBuilder
{
    /// <summary>
    /// Emplacement musical : ligne Note, sans durée propre (elle ne joue jamais). Chronique : ligne Micro avec sa durée.
    /// Une durée nulle est refusée pour la chronique, que le conducteur exige strictement positive.
    /// </summary>
    public static IReadOnlyList<ClockLine> Build(ClockTemplate template) =>
        [.. template.Slots.Select(slot => slot.Kind switch
        {
            ClockSlotKind.Chronicle => new ClockLine(RundownItemKind.Microphone, slot,
                slot.Duration > TimeSpan.Zero ? slot.Duration : TimeSpan.FromSeconds(1)),
            ClockSlotKind.Stop => new ClockLine(RundownItemKind.Stop, slot, TimeSpan.Zero),
            _ => new ClockLine(RundownItemKind.Note, slot, TimeSpan.Zero)
        })];
}

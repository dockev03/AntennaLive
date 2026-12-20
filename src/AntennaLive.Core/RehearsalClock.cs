namespace AntennaLive.Core;

/// <summary>
/// Horloge du studio décalable pour la répétition (CON-26, ADR-66). Hors répétition le décalage est nul et l'horloge est celle
/// du poste. Pendant une répétition, l'animateur choisit l'heure de départ (par exemple 10:00 pour l'émission de 10 h) et les
/// heures fixes du conducteur se déroulent à partir de là. Le décalage se lit et s'écrit depuis n'importe quel thread.
/// </summary>
public sealed class RehearsalClock(IClock inner) : IClock
{
    private long offsetTicks;

    public TimeSpan Offset => TimeSpan.FromTicks(Interlocked.Read(ref offsetTicks));

    public bool IsShifted => Interlocked.Read(ref offsetTicks) != 0;

    public DateTimeOffset Now => inner.Now + Offset;

    public DateTimeOffset UtcNow => inner.UtcNow + Offset;

    /// <summary>Fait paraître <paramref name="target"/> comme l'heure actuelle ; le temps continue de s'écouler normalement.</summary>
    public void ShiftTo(DateTimeOffset target) =>
        Interlocked.Exchange(ref offsetTicks, (target.UtcDateTime - inner.UtcNow.UtcDateTime).Ticks);

    /// <summary>Retour à l'heure du poste.</summary>
    public void Reset() => Interlocked.Exchange(ref offsetTicks, 0);
}

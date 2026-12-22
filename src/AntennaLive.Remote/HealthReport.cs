namespace AntennaLive.Remote;

/// <summary>Gravité d'un composant. Seuls <see cref="Down"/> et <see cref="Stale"/> font échouer une sonde.</summary>
public enum HealthStatus { Ok, Degraded, Down, Disabled, Stale }

/// <summary>État d'un composant : la gravité, et le détail en un mot (« xusb », « offline »…), jamais de chemin, titre ni secret.</summary>
public sealed record HealthComponent(HealthStatus Status, string State);

public sealed record HealthState(HealthComponent Audio, HealthComponent X32, HealthComponent AzuraCast);

/// <summary>
/// Dernière photo publiée par le studio (INS-14, ADR-83). Le serveur ne lit qu'elle : jamais le moteur audio ni les
/// intégrations. Trop ancienne, c'est que l'interface est figée ou fermée : tout est déclaré périmé.
/// </summary>
public sealed class HealthBoard(TimeProvider time)
{
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);
    private static readonly HealthComponent Old = new(HealthStatus.Stale, "stale");

    private sealed record Publication(HealthState State, long At);
    private Publication? last;

    public void Publish(HealthState state) => Volatile.Write(ref last, new Publication(state, time.GetTimestamp()));

    public HealthState Read() => Volatile.Read(ref last) is { } shot && time.GetElapsedTime(shot.At) <= MaxAge
        ? shot.State
        : new HealthState(Old, Old, Old);
}

public static class HealthRules
{
    public static bool Fails(HealthStatus status) => status is HealthStatus.Down or HealthStatus.Stale;

    /// <summary>
    /// État d'ensemble : seul l'audio peut faire échouer le studio. Une intégration en panne est un mode dégradé, pas une
    /// antenne coupée (règle 2).
    /// </summary>
    public static HealthStatus Overall(HealthState state) =>
        Fails(state.Audio.Status) ? state.Audio.Status
        : state.Audio.Status == HealthStatus.Degraded || Fails(state.X32.Status) || Fails(state.AzuraCast.Status)
            || state.X32.Status == HealthStatus.Degraded || state.AzuraCast.Status == HealthStatus.Degraded
            ? HealthStatus.Degraded : HealthStatus.Ok;
}

namespace AntennaLive.Core;

public enum ChronoMode { Stopwatch, Timer }

public enum ChronoPhase { Normal, Warning, Overrun }

/// <summary>
/// Chrono libre et minuteur de la colonne régie (ANI-04). Mesure sur l'horloge monotone injectée, sans timer interne :
/// l'interface lit <see cref="Elapsed"/> à son rythme. Réservé au thread de l'interface.
/// </summary>
public sealed class StudioChrono(TimeProvider time)
{
    public static readonly TimeSpan MaxTimer = TimeSpan.FromHours(3);

    /// <summary>Reste avant la fin à partir duquel le minuteur passe en alerte (comme CAR-05).</summary>
    public static readonly TimeSpan WarningAt = TimeSpan.FromSeconds(10);

    private TimeSpan accumulated;
    private long startedAt;

    public ChronoMode Mode { get; private set; }
    public TimeSpan Target { get; private set; }
    public bool IsRunning { get; private set; }

    public TimeSpan Elapsed => IsRunning ? accumulated + time.GetElapsedTime(startedAt) : accumulated;

    /// <summary>Temps restant du minuteur, négatif après la fin ; zéro pour le chrono libre.</summary>
    public TimeSpan Remaining => Mode == ChronoMode.Timer ? Target - Elapsed : TimeSpan.Zero;

    public ChronoPhase Phase => Mode != ChronoMode.Timer ? ChronoPhase.Normal
        : Remaining <= TimeSpan.Zero ? ChronoPhase.Overrun
        : Remaining <= WarningAt ? ChronoPhase.Warning : ChronoPhase.Normal;

    /// <summary>Passe en chrono libre, remis à zéro et arrêté.</summary>
    public void UseStopwatch()
    {
        Mode = ChronoMode.Stopwatch;
        Target = TimeSpan.Zero;
        Reset();
    }

    /// <summary>Passe en minuteur de cette durée (de 1 s à <see cref="MaxTimer"/>), remis à zéro et arrêté.</summary>
    public void UseTimer(TimeSpan target)
    {
        if (target <= TimeSpan.Zero || target > MaxTimer)
            throw new ArgumentOutOfRangeException(nameof(target));
        Mode = ChronoMode.Timer;
        Target = target;
        Reset();
    }

    public void Start()
    {
        if (IsRunning)
            return;
        startedAt = time.GetTimestamp();
        IsRunning = true;
    }

    public void Pause()
    {
        if (!IsRunning)
            return;
        accumulated = Elapsed;
        IsRunning = false;
    }

    public void Reset()
    {
        accumulated = TimeSpan.Zero;
        IsRunning = false;
    }
}

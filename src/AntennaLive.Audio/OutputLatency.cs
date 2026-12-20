namespace AntennaLive.Audio;

/// <summary>
/// Latence d'une sortie (AUD-15) : ce que la carte annonce, plus le retard du limiteur (AUD-13). Une valeur que le
/// pilote ne communique pas reste nulle : on n'invente pas de chiffre.
/// </summary>
public readonly record struct OutputLatency(TimeSpan? Device, TimeSpan Limiter)
{
    /// <summary>Latence totale de la sortie, ou nul si la carte ne l'annonce pas.</summary>
    public TimeSpan? Total => Device + Limiter;

    public static TimeSpan FromFrames(int frames) => TimeSpan.FromSeconds((double)frames / Player.SampleRate);
}

using AntennaLive.Audio;

namespace AntennaLive.App;

public enum CartridgePhase { Empty, Unavailable, Ready, Playing, Ending, Paused }

/// <summary>État affichable d'une cartouche, déduit de l'instantané de son lecteur dédié.</summary>
public readonly record struct CartridgeState(CartridgePhase Phase, TimeSpan Remaining, double Progress)
{
    public bool IsOnAir => Phase is CartridgePhase.Playing or CartridgePhase.Ending;

    /// <summary>En lecture ou en pause : la cartouche ne peut être ni remplacée ni (en lecture) éjectée.</summary>
    public bool IsLocked => Phase is CartridgePhase.Playing or CartridgePhase.Ending or CartridgePhase.Paused;

    /// <summary>
    /// Une cartouche n'est reconnue que si le lecteur porte l'instance exacte de <paramref name="display"/> transmise au
    /// chargement. Sans elle (fichier absent, sortie inactive), elle est affectée mais non chargée.
    /// </summary>
    public static CartridgeState Resolve(bool assigned, PlaybackDisplay? display, PlayerSnapshot snapshot, TimeSpan duration)
    {
        if (!assigned)
            return new(CartridgePhase.Empty, TimeSpan.Zero, 0);
        if (display is null || !ReferenceEquals(snapshot.Display, display) || snapshot.State == PlayerState.Empty)
            return new(CartridgePhase.Unavailable, duration, 0);

        var total = snapshot.Duration > TimeSpan.Zero ? snapshot.Duration : duration;
        double progress = total > TimeSpan.Zero ? Math.Clamp(snapshot.Position / total, 0, 1) : 0;
        var remaining = snapshot.Position < total ? total - snapshot.Position : TimeSpan.Zero;
        return snapshot.State switch
        {
            PlayerState.Playing => new(CartridgePhase.Playing, remaining, progress),
            PlayerState.Ending => new(CartridgePhase.Ending, remaining, progress),
            PlayerState.Paused => new(CartridgePhase.Paused, remaining, progress),
            _ => new(CartridgePhase.Ready, total, 0)
        };
    }

    /// <summary>Compteur au dixième, sans arrondi vers le haut : 0:00.0 n'est affiché qu'à la fin réelle.</summary>
    public static string Format(TimeSpan time)
    {
        long tenths = Math.Max(0, time.Ticks) / (TimeSpan.TicksPerSecond / 10);
        return $"{tenths / 600}:{tenths / 10 % 60:D2}.{tenths % 10}";
    }
}

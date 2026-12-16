using AntennaLive.Audio;

namespace AntennaLive.App;

public enum CartButtonPhase { Empty, Ready, Playing, Ending }

/// <summary>État affichable d'un bouton du cart wall, déduit de l'instantané du lecteur de la voie.</summary>
public readonly record struct CartButtonState(CartButtonPhase Phase, TimeSpan Remaining, double Progress)
{
    public bool IsPlaying => Phase is CartButtonPhase.Playing or CartButtonPhase.Ending;

    /// <summary>
    /// Un bouton ne joue que si le lecteur diffuse l'instance exacte de <paramref name="display"/> qu'il a fournie
    /// au chargement : deux boutons portant le même son ne s'allument pas ensemble. En boucle, la position et le
    /// temps restant portent sur le tour en cours.
    /// </summary>
    public static CartButtonState Resolve(bool assigned, PlaybackDisplay? display, PlayerSnapshot snapshot, bool loop = false)
    {
        if (!assigned)
            return new(CartButtonPhase.Empty, TimeSpan.Zero, 0);

        if (display is null || !ReferenceEquals(snapshot.Display, display) ||
            snapshot.State is not (PlayerState.Playing or PlayerState.Ending))
            return new(CartButtonPhase.Ready, TimeSpan.Zero, 0);

        var position = snapshot.Position;
        if (loop && snapshot.Duration > TimeSpan.Zero)
            position = TimeSpan.FromTicks(position.Ticks % snapshot.Duration.Ticks);
        double progress = snapshot.Duration > TimeSpan.Zero ? Math.Clamp(position / snapshot.Duration, 0, 1) : 0;
        var remaining = position < snapshot.Duration ? snapshot.Duration - position : TimeSpan.Zero;
        var phase = snapshot.State == PlayerState.Ending ? CartButtonPhase.Ending : CartButtonPhase.Playing;
        return new(phase, remaining, progress);
    }
}

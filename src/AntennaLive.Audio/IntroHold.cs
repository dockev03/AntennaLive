namespace AntennaLive.Audio;

/// <summary>
/// Boucle d'intro (MED-09) d'un lecteur : tant qu'elle tient, le titre revient au cue in à la fin d'intro. Lue par le
/// décodeur, écrite par n'importe quel thread, sans verrou.
/// </summary>
public sealed class IntroHold
{
    private volatile bool micOpen;
    private volatile bool manual;

    /// <summary>Micro ouvert sur la X32 (X32-04). Un état inconnu compte comme fermé : pas de boucle sans certitude.</summary>
    public bool MicOpen
    {
        get => micOpen;
        set => micOpen = value;
    }

    /// <summary>Boucle demandée au bouton du lecteur, pour tout titre qui a une fin d'intro. Retombe au titre suivant.</summary>
    public bool Manual
    {
        get => manual;
        set => manual = value;
    }

    internal bool Holds(bool micLoop) => manual || (micLoop && micOpen);
}

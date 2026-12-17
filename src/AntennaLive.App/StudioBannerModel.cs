namespace AntennaLive.App;

/// <summary>
/// Contexte du bandeau supérieur commun aux trois écrans (UI.md) : ON AIR et compteur de parole (ANI-02), horloge (ANI-01),
/// bouton panique (ANI-03). Une seule instance, partagée par les fenêtres.
/// </summary>
public sealed class StudioBannerModel(StudioClock clock, MicOnAir? mic, PanicService panic, PanicHold hold)
{
    public StudioClock Clock { get; } = clock;
    public MicOnAir? Mic { get; } = mic;
    public PanicService Panic { get; } = panic;
    public PanicHold Hold { get; } = hold;
}

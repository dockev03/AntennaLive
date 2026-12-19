namespace AntennaLive.Tools.AzuraCast;

public sealed partial class SimulatedStation
{
    /// <summary>Flux public écouté par le retour H24 (AZC-12). Sans boucle MP3, il répond 503.</summary>
    public SimulatedStream Stream { get; set; } = new([], StreamTone.BitRate / 8);
}

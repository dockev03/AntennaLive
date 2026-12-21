using AntennaLive.Core;

namespace AntennaLive.Audio;

/// <summary>
/// Traitement par catégorie (AUD-14) d'un titre de la médiathèque, demandé hors du rendu à l'ouverture du fichier.
/// Nul : le titre passe sans traitement.
/// </summary>
public interface ITrackProcessingSource
{
    ValueTask<ProcessingParameters?> ResolveAsync(long mediaId, CancellationToken token);
}

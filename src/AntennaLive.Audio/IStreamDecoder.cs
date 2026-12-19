namespace AntennaLive.Audio;

/// <summary>
/// Flux réseau décodé (AZC-12), lu par un seul thread de fond, jamais par le moteur. Bloque jusqu'à recevoir du son.
/// </summary>
public interface IStreamDecoder : IDisposable
{
    /// <summary>Échantillons stéréo entrelacés à <see cref="Player.SampleRate"/>. Zéro : fin du flux.</summary>
    int Read(Span<float> stereo);
}

/// <summary>Ouvre le flux ; une connexion impossible lève une exception.</summary>
public delegate IStreamDecoder StreamDecoderFactory(Uri source, CancellationToken token);

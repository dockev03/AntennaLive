using System.Runtime.Versioning;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>
/// Flux Icecast MP3 ou AAC (AZC-12) décodé par Media Foundation, comme les fichiers de la médiathèque : aucun paquet de
/// plus. Ramené en stéréo à <see cref="Player.SampleRate"/>.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MediaFoundationStreamDecoder : IStreamDecoder
{
    private readonly MediaFoundationReader reader;
    private readonly ISampleProvider source;

    private MediaFoundationStreamDecoder(Uri stream)
    {
        reader = new MediaFoundationReader(stream.AbsoluteUri, new MediaFoundationReader.MediaFoundationReaderSettings
        {
            RequestFloatOutput = true,
            RepositionInRead = false
        });
        try
        {
            source = DecodedTrack.ConvertToStereo(reader);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    public static IStreamDecoder Open(Uri stream, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (stream.Scheme is not ("http" or "https"))
            throw new ArgumentException("Expected an http or https stream.", nameof(stream));
        return new MediaFoundationStreamDecoder(stream);
    }

    public int Read(Span<float> stereo) => source.Read(stereo);

    public void Dispose() => reader.Dispose();
}

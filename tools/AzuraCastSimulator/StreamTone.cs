using System.Runtime.Versioning;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AntennaLive.Tools.AzuraCast;

/// <summary>Boucle du flux simulé (AZC-12) : un fichier MP3 fourni, sinon un la à 440 Hz encodé par Media Foundation.</summary>
public static class StreamTone
{
    public const int BitRate = 128_000;

    /// <summary>Vide si le poste n'a pas d'encodeur MP3 ou si le fichier est illisible : le flux répond alors 503.</summary>
    public static byte[] Load(string? file)
    {
        if (file is not null)
        {
            try
            {
                return File.ReadAllBytes(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
        return OperatingSystem.IsWindows() ? Encode() : [];
    }

    [SupportedOSPlatform("windows")]
    private static byte[] Encode()
    {
        string path = Path.Combine(Path.GetTempPath(), $"azuracast-sim-{Guid.NewGuid():N}.mp3");
        try
        {
            MediaFoundationApi.Startup();
            var tone = new SignalGenerator(44_100, 2) { Frequency = 440, Gain = 0.25, Type = SignalGeneratorType.Sin }
                .Take(TimeSpan.FromSeconds(10));
            MediaFoundationEncoder.EncodeToMp3(tone.ToWaveProvider16(), path, BitRate);
            return File.ReadAllBytes(path);
        }
        catch (Exception)
        {
            return [];
        }
        finally
        {
            File.Delete(path);
        }
    }
}

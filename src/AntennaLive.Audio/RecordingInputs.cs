using System.Runtime.Versioning;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>Entrée son Windows proposée à l'enregistreur rapide (CAR-10).</summary>
public sealed record RecordingDevice(string Id, string Name);

internal delegate void RecordingData(ReadOnlySpan<byte> data);

internal interface IRecordingInput : IDisposable
{
    WaveFormat Format { get; }

    /// <summary><paramref name="data"/> est appelé sur le thread de capture ; <paramref name="lost"/> si l'entrée s'arrête d'elle-même.</summary>
    void Start(RecordingData data, Action lost);
}

internal interface IRecordingInputs
{
    IReadOnlyList<RecordingDevice> List();

    /// <summary>Identifiant nul : entrée par défaut de Windows.</summary>
    IRecordingInput Open(string? id);
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsRecordingInputs : IRecordingInputs
{
    public IReadOnlyList<RecordingDevice> List()
    {
        using var enumerator = new MMDeviceEnumerator();
        var found = new List<RecordingDevice>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
        {
            using (device)
                found.Add(new(device.ID, device.FriendlyName));
        }
        return found;
    }

    public IRecordingInput Open(string? id)
    {
        using var enumerator = new MMDeviceEnumerator();
        var device = id is null
            ? enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)
            : enumerator.GetDevice(id);
        return new Input(new WasapiRecorderBuilder()
            .WithDevice(device)
            .WithSharedMode()
            .WithEventSync()
            .WithMmcssThreadPriority("Audio")
            .Build());
    }

    private sealed class Input(WasapiRecorder recorder) : IRecordingInput
    {
        private volatile bool closing;

        public WaveFormat Format => recorder.WaveFormat;

        public void Start(RecordingData data, Action lost)
        {
            recorder.DataAvailable += (buffer, _, _, _) => data(buffer);
            recorder.RecordingStopped += (_, _) =>
            {
                if (!closing)
                    lost();
            };
            recorder.StartRecording();
        }

        public void Dispose()
        {
            closing = true;
            try
            {
                recorder.StopRecording();
            }
            catch (Exception)
            {
                // Entrée déjà retirée : il n'y a plus rien à arrêter.
            }
            recorder.Dispose();
        }
    }
}

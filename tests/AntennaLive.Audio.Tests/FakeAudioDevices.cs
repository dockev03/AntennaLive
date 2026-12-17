using NAudio.Wave;

namespace AntennaLive.Audio.Tests;

/// <summary>Cartes simulées, la première étant la sortie Windows par défaut. Ouvrir une carte absente échoue.</summary>
internal sealed class FakeAudioDevices(params (string Id, IWavePlayer Device)[] devices) : IAudioDevices
{
    private readonly HashSet<string> missing = [];

    public string? DefaultId { get; set; } = devices.Length > 0 ? devices[0].Id : null;
    public List<string> Opened { get; } = [];

    public static AudioDevice Describe(string id) => new(id, $"Carte {id}");

    public void Remove(string id)
    {
        lock (missing)
            missing.Add(id);
    }

    public void Restore(string id)
    {
        lock (missing)
            missing.Remove(id);
    }

    public IReadOnlyList<AudioDevice> List() => [.. devices.Where(item => IsActive(item.Id)).Select(item => Describe(item.Id))];
    public AudioDevice? Default() => DefaultId is { } id && IsActive(id) ? Describe(id) : null;

    public bool IsActive(string id)
    {
        lock (missing)
            return !missing.Contains(id) && devices.Any(item => item.Id == id);
    }

    public IWavePlayer Open(string id)
    {
        if (!IsActive(id))
            throw new IOException();
        Opened.Add(id);
        return devices.First(item => item.Id == id).Device;
    }
}

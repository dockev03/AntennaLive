using System.Collections.Concurrent;
using AntennaLive.Audio;
using NAudio.Wave;

namespace AntennaLive.App.Tests;

/// <summary>Cartes son simulées qui rendent en continu. La première est la sortie Windows par défaut.</summary>
internal sealed class FakeAudioDevices(params string[] ids) : IAudioDevices
{
    private readonly ConcurrentDictionary<string, bool> missing = new();

    public static AudioDevice Describe(string id) => new(id, $"Carte {id}", id.StartsWith("shared") ? "Carte commune" : id);
    public void Remove(string id) => missing[id] = true;
    public void Restore(string id) => missing.TryRemove(id, out _);
    public IReadOnlyList<AudioDevice> List() => [.. ids.Where(IsActive).Select(Describe)];
    public AudioDevice? Default() => IsActive(ids[0]) ? Describe(ids[0]) : null;
    public bool IsActive(string id) => ids.Contains(id) && !missing.ContainsKey(id);
    public IWavePlayer Open(string id) => IsActive(id) ? new RenderingDevice() : throw new IOException();
}

using System.Runtime.Versioning;
using System.Text.Json.Serialization;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>Sortie son Windows. <paramref name="Adapter"/> : carte physique qui la porte, parfois commune à plusieurs sorties.</summary>
public sealed record AudioDevice(string Id, string Name, string Adapter = "")
{
    public bool IsSameAs(AudioDevice? other) => other is not null && SameId(Id, other.Id);
    internal static bool SameId(string? left, string? right) =>
        left is not null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Cartes du mixage interne (AUD-10). Programme nul = sortie Windows par défaut ; casque nul = pas de pré-écoute.</summary>
public sealed record MixDevices(AudioDevice? Program = null, AudioDevice? Headphones = null, AudioDevice? Backup = null)
{
    /// <summary>La même sortie sert deux fois : refusé, la pré-écoute pourrait aller à l'antenne (ADR-30).</summary>
    [JsonIgnore]
    public bool HasDuplicate =>
        Headphones?.IsSameAs(Program) == true || Backup?.IsSameAs(Program) == true || Backup?.IsSameAs(Headphones) == true;

    [JsonIgnore]
    public bool IsValid => !HasDuplicate && (Backup is null || Headphones is not null);

    /// <summary>Deux sorties distinctes d'une même carte : permis, mais certains pilotes y envoient le même son.</summary>
    [JsonIgnore]
    public bool SharesAdapter =>
        SameAdapter(Program, Headphones) || SameAdapter(Program, Backup);

    private static bool SameAdapter(AudioDevice? left, AudioDevice? right) =>
        left is not null && right is not null && left.Adapter != "" && left.Adapter == right.Adapter;
}

/// <summary>La carte choisie pour le programme est absente. Aucun repli : une autre carte pourrait être celle du casque.</summary>
public sealed class ProgramDeviceMissingException(string? name) : Exception("Program audio device unavailable.")
{
    public string? DeviceName { get; } = name;
}

internal interface IAudioDevices
{
    IReadOnlyList<AudioDevice> List();
    AudioDevice? Default();
    bool IsActive(string id);
    IWavePlayer Open(string id);
}

[SupportedOSPlatform("windows")]
internal sealed class WindowsAudioDevices : IAudioDevices
{
    public IReadOnlyList<AudioDevice> List()
    {
        using var enumerator = new MMDeviceEnumerator();
        var found = new List<AudioDevice>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
                found.Add(Describe(device));
        }
        return found;
    }

    public AudioDevice? Default()
    {
        using var enumerator = new MMDeviceEnumerator();
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var device) || device is null)
            return null;
        using (device)
            return Describe(device);
    }

    public bool IsActive(string id)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDevice(id);
            return device.State == DeviceState.Active;
        }
        catch (Exception)
        {
            // Identifiant inconnu de Windows ou service audio arrêté : la carte n'est pas utilisable.
            return false;
        }
    }

    // Carte fixe, jamais le suivi de la sortie par défaut : Windows pourrait déplacer le programme vers le casque.
    // Le périphérique reste au lecteur WASAPI, qui s'en sert jusqu'à sa fermeture.
    public IWavePlayer Open(string id)
    {
        using var enumerator = new MMDeviceEnumerator();
        return new WasapiPlayerBuilder()
            .WithDevice(enumerator.GetDevice(id))
            .WithSharedMode()
            .WithEventSync()
            .WithLatency(20)
            .WithMmcssThreadPriority("Pro Audio")
            .Build();
    }

    private static AudioDevice Describe(MMDevice device) => new(device.ID, device.FriendlyName, device.DeviceFriendlyName);
}

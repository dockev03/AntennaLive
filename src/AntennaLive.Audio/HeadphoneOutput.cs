using System.Runtime.Versioning;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>
/// Off : aucune carte choisie, ou sortie autre que le mixage interne. Refused : la carte du casque est celle du programme.
/// </summary>
public enum HeadphoneState { Off, Main, Backup, Missing, Refused }

/// <summary>
/// Pré-écoute au casque en mixage interne (ADR-30). Ne lit que le lecteur de pré-écoute, jamais le programme, et n'ouvre
/// jamais la carte du programme. Carte perdue : secours ; secours perdu aussi : pré-écoute coupée.
/// Aucune méthode ne lève d'exception : un casque en panne ne touche pas l'antenne.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class HeadphoneOutput : IDisposable
{
    private static readonly TimeSpan WatchPeriod = TimeSpan.FromSeconds(1);
    private readonly Player preview;
    private readonly IWaveProvider source;
    private readonly IAudioDevices devices;
    private readonly Lock gate = new();
    private readonly Timer watch;
    private MixDevices choice = new();
    private string? programId;
    private WasapiOutput? output;
    private string? openId;
    private volatile HeadphoneState state;

    public HeadphoneOutput(Player preview, IWaveProvider source, IAudioDevices devices)
    {
        this.preview = preview;
        this.source = source;
        this.devices = devices;
        watch = new Timer(_ => Check());
    }

    public HeadphoneState State => state;
    public bool IsOnline => state is HeadphoneState.Main or HeadphoneState.Backup;

    /// <summary>Latence de la carte du casque ouverte (AUD-15).</summary>
    public TimeSpan? Latency
    {
        get
        {
            lock (gate)
                return IsOnline ? output?.Latency : null;
        }
    }

    /// <param name="program">Carte réellement ouverte pour le programme, même quand le réglage est « Windows par défaut ».</param>
    public void Open(string program, MixDevices selected)
    {
        lock (gate)
        {
            CloseDevice();
            programId = program;
            choice = selected;
            if (!TryMain() && !TryBackup())
                Cut();
            watch.Change(WatchPeriod, WatchPeriod);
        }
    }

    /// <summary>Avant un nouvel extrait : reprend la carte principale si elle est revenue, jamais pendant un extrait.</summary>
    public void PrepareExcerpt()
    {
        lock (gate)
        {
            if (state != HeadphoneState.Backup || choice.Headphones is not { } main || !CanUse(main.Id))
                return;
            CloseDevice();
            if (!TryMain() && !TryBackup())
                Cut();
        }
    }

    /// <summary>Surveillance : perte sans notification du pilote, et retour d'une carte après coupure.</summary>
    internal void Check()
    {
        if (!gate.TryEnter())
            return;
        try
        {
            if (programId is null)
                return;
            if (output is { } current)
            {
                if (!current.IsOnline || !devices.IsActive(openId!))
                    Replace(current);
            }
            else if (!TryMain() && !TryBackup())
                preview.Read([]); // Sans carte, personne d'autre ne vide les commandes de ce lecteur.
        }
        finally
        {
            gate.Exit();
        }
    }

    public void Close()
    {
        lock (gate)
        {
            watch.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            programId = null;
            state = HeadphoneState.Off;
            CloseDevice();
        }
    }

    // Appelé par le thread de rendu de la carte : il ne peut pas attendre sa propre fermeture.
    private void OnLost(WasapiOutput lost) => Task.Run(() =>
    {
        lock (gate)
            Replace(lost);
    });

    private void Replace(WasapiOutput lost)
    {
        if (!ReferenceEquals(output, lost))
            return;
        bool wasMain = state == HeadphoneState.Main;
        CloseDevice(); // Toujours avant d'ouvrir la suivante : un seul lecteur à la fois sur la pré-écoute.
        if (!wasMain || !TryBackup())
            Cut();
    }

    // L'état change avant le déchargement : un extrait demandé au même instant est refusé, ou déchargé avec le reste.
    private void Cut()
    {
        state = choice.Headphones is null ? HeadphoneState.Off
            : AudioDevice.SameId(choice.Headphones.Id, programId) ? HeadphoneState.Refused : HeadphoneState.Missing;
        preview.Read([]);
        try
        {
            _ = preview.UnloadAsync().AsTask();
        }
        catch (InvalidOperationException)
        {
            // Lecteur déjà libéré : l'application se ferme.
        }
        preview.Read([]);
    }

    private bool TryMain() => TryOpen(choice.Headphones, HeadphoneState.Main);
    private bool TryBackup() => TryOpen(choice.Backup, HeadphoneState.Backup);

    private bool CanUse(string id) => !AudioDevice.SameId(id, programId) && devices.IsActive(id);

    private bool TryOpen(AudioDevice? device, HeadphoneState opened)
    {
        if (device is null || !CanUse(device.Id))
            return false;

        var candidate = new WasapiOutput(source, () => devices.Open(device.Id));
        candidate.Lost += OnLost;
        try
        {
            candidate.Start(CancellationToken.None);
        }
        catch (Exception)
        {
            // Carte occupée, retirée entre-temps ou incompatible : l'appelant essaie la suivante ou coupe.
            candidate.Lost -= OnLost;
            candidate.Dispose();
            return false;
        }
        output = candidate;
        openId = device.Id;
        state = opened;
        return true;
    }

    private void CloseDevice()
    {
        if (output is null)
            return;
        output.Lost -= OnLost;
        output.Dispose();
        output = null;
        openId = null;
    }

    public void Dispose()
    {
        Close();
        watch.Dispose();
    }
}

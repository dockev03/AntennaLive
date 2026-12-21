using System.Runtime.Versioning;
using AntennaLive.Core;
using NAudio.Wave;

namespace AntennaLive.Audio;

/// <summary>XUsb : une paire par lecteur vers la console. Mix : AntennaLive mélange sur la sortie Windows (AUD-10).</summary>
public enum OutputMode { Offline, XUsb, Mix }
public enum PreviewPoint { Start, IntroEnd, End, Full }

[SupportedOSPlatform("windows")]
public sealed class StudioOutput : IAsyncDisposable
{
    private readonly StudioPlayers players;
    private readonly Func<IXUsbDriver> openDriver;
    private readonly IAudioDevices devices;
    private readonly HeadphoneOutput headphones;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private volatile IXUsbDriver? driver;
    private volatile WasapiOutput? mix;
    private volatile bool mixRequested;
    private volatile MixDevices selection = new();
    private volatile AudioDevice? program;
    private volatile SilenceSettings silence = new();
    private bool disposed;

    public StudioOutput(StudioPlayers players)
        : this(players, () => new XUsbDriver(), new WindowsAudioDevices()) { }

    internal StudioOutput(StudioPlayers players, Func<IXUsbDriver> openDriver, IAudioDevices devices)
    {
        this.players = players;
        this.openDriver = openDriver;
        this.devices = devices;
        headphones = new HeadphoneOutput(players[PlayerId.Preview], players.HeadphoneSource, devices);
    }

    public OutputMode Mode => driver?.IsOnline == true ? OutputMode.XUsb
        : mix?.IsOnline == true ? OutputMode.Mix : OutputMode.Offline;

    /// <summary>Vrai quand le mixage interne remplace une X-USB demandée mais absente : le studio est en mode dégradé.</summary>
    public bool IsFallback => Mode == OutputMode.Mix && !mixRequested;

    /// <summary>Ce lecteur est-il entendu sur la sortie active ? La pré-écoute l'est sur sa paire X-USB ou au casque.</summary>
    public bool IsAudible(PlayerId id) => Mode switch
    {
        OutputMode.XUsb => true,
        OutputMode.Mix => id != PlayerId.Preview || headphones.IsOnline,
        _ => false
    };

    /// <summary>Retour H24 sur la pré-écoute (AZC-12) : paire PFL de la X-USB, ou casque disponible en mixage interne.</summary>
    public bool CanPflH24 => Mode switch
    {
        OutputMode.XUsb => true,
        OutputMode.Mix => headphones.IsOnline,
        _ => false
    };

    /// <summary>Retour H24 sur la paire d'une tranche X32 (AZC-12) : seulement par la X-USB.</summary>
    public bool HasConsolePairs => Mode == OutputMode.XUsb;

    /// <summary>Casque du mixage interne (ADR-30) ; <see cref="HeadphoneState.Off"/> dans les autres modes.</summary>
    public HeadphoneState Headphones => Mode == OutputMode.Mix ? headphones.State : HeadphoneState.Off;

    /// <summary>Cartes choisies. Celle du programme ne change qu'à la prochaine activation.</summary>
    public MixDevices Devices => selection;

    /// <summary>Carte du programme réellement ouverte en mixage interne.</summary>
    public AudioDevice? ProgramDevice => Mode == OutputMode.Mix ? program : null;

    public SilenceSettings Silence => silence;

    /// <summary>
    /// Latence de la sortie du programme (AUD-15) : paires X-USB ou carte du mixage interne, retard du limiteur compris.
    /// Nul hors ligne. Lue hors du rendu, sur les valeurs fixées à l'activation.
    /// </summary>
    public OutputLatency? ProgramLatency => Mode switch
    {
        OutputMode.XUsb => new OutputLatency(driver?.OutputLatencyFrames is { } frames ? OutputLatency.FromFrames(frames) : null,
            players.LimiterDelay),
        OutputMode.Mix => new OutputLatency(mix?.Latency, players.LimiterDelay),
        _ => null
    };

    /// <summary>Latence de la carte du casque en mixage interne (AUD-15). La pré-écoute ne passe pas par le limiteur.</summary>
    public OutputLatency? HeadphoneLatency => Mode == OutputMode.Mix && headphones.IsOnline
        ? new OutputLatency(headphones.Latency, TimeSpan.Zero) : null;

    /// <summary>Limiteur de sortie (AUD-13), appliqué au bloc suivant même pendant la diffusion.</summary>
    public void ConfigureLimiter(LimiterSettings settings) => players.ConfigureLimiter(settings);

    public LimiterSettings? Limiter => players.Limiter;

    public bool TryStartOutputTest(RoutingMatrix routes, PlayerId id, bool right)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)id, (uint)PlayerId.Preview);
        if (!lifecycle.Wait(0))
            return false;
        try
        {
            return Mode == OutputMode.XUsb && players.TryStartOutputTest(routes, id, right);
        }
        finally
        {
            lifecycle.Release();
        }
    }

    public void StopOutputTest() => players.StopOutputTest();

    public void ConfigureSilence(SilenceSettings settings)
    {
        if (!settings.IsValid)
            throw new ArgumentOutOfRangeException(nameof(settings));
        silence = settings;
        ResetSilence();
    }

    public void ResetSilence() => players.ResetSilenceMeter(silence);

    public ProgramSilence ReadSilence()
    {
        if (players.SilenceMeter is not { } meter)
            return ProgramSilence.Off;
        var mode = Mode;
        if (mode == OutputMode.Offline || (mode == OutputMode.Mix && !mixRequested))
            return ProgramSilence.Unavailable;
        return meter.Read();
    }

    public Task<IReadOnlyList<AudioDevice>> ListDevicesAsync(CancellationToken token) => Task.Run(devices.List, token);

    /// <summary>La sortie Windows par défaut du moment, pour contrôler le réglage avant de l'enregistrer.</summary>
    public Task<AudioDevice?> DefaultDeviceAsync(CancellationToken token) => Task.Run(devices.Default, token);

    /// <summary>Le casque change tout de suite, sans toucher au programme en cours.</summary>
    public Task SelectDevicesAsync(MixDevices selected, CancellationToken token)
    {
        if (!selected.IsValid)
            throw new ArgumentException("Program, headphones and backup must be distinct devices.", nameof(selected));
        return Task.Run(async () =>
        {
            await lifecycle.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var previous = selection;
                selection = selected;
                if (ProgramDevice is { } current &&
                    (previous.Headphones != selected.Headphones || previous.Backup != selected.Backup))
                    headphones.Open(current.Id, selected);
            }
            finally
            {
                lifecycle.Release();
            }
        }, token);
    }

    public Task StartAsync(bool mixOnly, CancellationToken token) => Task.Run(async () =>
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Mode != OutputMode.Offline)
                return;

            Close();
            ResetSilence();
            mixRequested = mixOnly;
            if (!mixOnly)
            {
                var monitor = silence;
                if ((monitor.Enabled && TryStartDriver(monitor.UsbPair, token)) || TryStartDriver(null, token))
                    return;
            }

            token.ThrowIfCancellationRequested();
            var target = FindProgram();
            program = target;
            mix = new WasapiOutput(players.MixProgram, () => devices.Open(target.Id));
            try
            {
                await mix.StartAsync(token).ConfigureAwait(false);
                headphones.Open(target.Id, selection);
            }
            catch
            {
                Close();
                throw;
            }
        }
        finally
        {
            lifecycle.Release();
        }
    }, token);

    private AudioDevice FindProgram()
    {
        if (selection.Program is not { } chosen)
            return devices.Default() ?? throw new ProgramDeviceMissingException(null);
        return devices.IsActive(chosen.Id) ? chosen : throw new ProgramDeviceMissingException(chosen.Name);
    }

    private bool TryStartDriver(int? firstInput, CancellationToken token)
    {
        IXUsbDriver? candidate = null;
        try
        {
            candidate = openDriver();
            if (candidate.OutputChannels < RoutingMatrix.ChannelCount)
                return false;

            token.ThrowIfCancellationRequested();
            if (firstInput is { } input)
            {
                if (candidate.InputChannels <= input)
                    return false;
                candidate.StartDuplex(players, input);
            }
            else
                candidate.Start(players);
            token.ThrowIfCancellationRequested();
            if (!candidate.IsOnline)
                return false;

            driver = candidate;
            candidate = null;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Missing, busy or incompatible ASIO driver. The UI reports the fallback.
            return false;
        }
        finally
        {
            if (candidate is not null)
            {
                candidate.Dispose();
                if (firstInput is not null)
                    ResetSilence();
            }
        }
    }

    public Task PreviewAsync(string path, bool fromEnd, CancellationToken token) =>
        PreviewAsync(path, default, fromEnd ? PreviewPoint.End : PreviewPoint.Start, token);

    public async Task PreviewAsync(string path, PlaybackMarkers markers, PreviewPoint point, CancellationToken token,
        MediaLoudness loudness = default, long? mediaId = null)
    {
        Func<bool> stillActive;
        if (driver is { IsOnline: true } activeDriver)
            stillActive = () => ReferenceEquals(driver, activeDriver) && activeDriver.IsOnline;
        else if (mix is { IsOnline: true } activeMix)
        {
            await Task.Run(headphones.PrepareExcerpt, token).ConfigureAwait(false);
            stillActive = () => ReferenceEquals(mix, activeMix) && activeMix.IsOnline && headphones.IsOnline;
        }
        else
            stillActive = () => false;

        if (!stillActive())
            throw new InvalidOperationException("PFL requires the X-USB output or a headphone device.");
        await players[PlayerId.Preview].PlayPreviewAsync(path, markers, point, stillActive, token, loudness, mediaId).ConfigureAwait(false);
    }

    public ValueTask StopPreviewAsync() => players[PlayerId.Preview].UnloadAsync();

    /// <summary>État de la pré-écoute, lu sans verrou par l'éditeur de marqueurs (MED-08) pour la tête de lecture.</summary>
    public PlayerSnapshot PreviewSnapshot => players[PlayerId.Preview].Snapshot;

    public Task StopAsync(CancellationToken token) => Task.Run(() => StopAsync(false, token), token);

    private async Task StopAsync(bool disposing, CancellationToken token)
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            disposed |= disposing;
            Close();
        }
        finally
        {
            lifecycle.Release();
        }
    }

    private void Close()
    {
        players.StopOutputTest();
        if (driver == null && mix == null)
            return;
        players.SetRundownLaunch(null);

        headphones.Close();
        driver?.Dispose();
        driver = null;
        mix?.Dispose();
        mix = null;
        players.PauseAll();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(true, CancellationToken.None).ConfigureAwait(false);
        headphones.Dispose();
    }
}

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
    private readonly Func<IWaveProvider, WasapiOutput> createMix;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private volatile IXUsbDriver? driver;
    private volatile WasapiOutput? mix;
    private volatile bool mixRequested;
    private bool disposed;

    public StudioOutput(StudioPlayers players)
        : this(players, () => new XUsbDriver(), program => new WasapiOutput(program)) { }

    internal StudioOutput(StudioPlayers players, Func<IXUsbDriver> openDriver, Func<IWaveProvider, WasapiOutput> createMix)
    {
        this.players = players;
        this.openDriver = openDriver;
        this.createMix = createMix;
    }

    public OutputMode Mode => driver?.IsOnline == true ? OutputMode.XUsb
        : mix?.IsOnline == true ? OutputMode.Mix : OutputMode.Offline;

    /// <summary>Vrai quand le mixage interne remplace une X-USB demandée mais absente : le studio est en mode dégradé.</summary>
    public bool IsFallback => Mode == OutputMode.Mix && !mixRequested;

    /// <summary>Ce lecteur est-il entendu sur la sortie active ? La pré-écoute ne l'est que sur sa paire X-USB.</summary>
    public bool IsAudible(PlayerId id) => Mode switch
    {
        OutputMode.XUsb => true,
        OutputMode.Mix => id != PlayerId.Preview,
        _ => false
    };

    public Task StartAsync(bool mixOnly, CancellationToken token) => Task.Run(async () =>
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Mode != OutputMode.Offline)
                return;

            Close();
            mixRequested = mixOnly;
            if (!mixOnly && TryStartDriver(token))
                return;

            token.ThrowIfCancellationRequested();
            mix = createMix(players.MixProgram);
            try
            {
                await mix.StartAsync(token).ConfigureAwait(false);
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

    private bool TryStartDriver(CancellationToken token)
    {
        IXUsbDriver? candidate = null;
        try
        {
            candidate = openDriver();
            if (candidate.OutputChannels < RoutingMatrix.ChannelCount)
                return false;

            token.ThrowIfCancellationRequested();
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
            candidate?.Dispose();
        }
    }

    public Task PreviewAsync(string path, bool fromEnd, CancellationToken token) =>
        PreviewAsync(path, default, fromEnd ? PreviewPoint.End : PreviewPoint.Start, token);

    public async Task PreviewAsync(string path, PlaybackMarkers markers, PreviewPoint point, CancellationToken token)
    {
        var activeDriver = driver;
        if (activeDriver?.IsOnline != true)
            throw new InvalidOperationException("PFL requires the X-USB output.");

        await players[PlayerId.Preview].PlayPreviewAsync(path, markers, point,
            () => ReferenceEquals(driver, activeDriver) && activeDriver.IsOnline, token).ConfigureAwait(false);
    }

    public ValueTask StopPreviewAsync() => players[PlayerId.Preview].UnloadAsync();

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
        if (driver == null && mix == null)
            return;
        players.SetRundownLaunch(null);

        driver?.Dispose();
        driver = null;
        mix?.Dispose();
        mix = null;
        players.PauseAll();
    }

    public ValueTask DisposeAsync() => new(StopAsync(true, CancellationToken.None));
}

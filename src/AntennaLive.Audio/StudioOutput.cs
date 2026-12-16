using System.Runtime.Versioning;
using AntennaLive.Core;

namespace AntennaLive.Audio;

public enum OutputMode { Offline, XUsb, Wasapi }
public enum PreviewPoint { Start, IntroEnd, End, Full }

[SupportedOSPlatform("windows")]
public sealed class StudioOutput : IAsyncDisposable
{
    private readonly StudioPlayers players;
    private readonly Func<IXUsbDriver> openDriver;
    private readonly Func<Player, WasapiOutput> createFallback;
    private readonly SemaphoreSlim lifecycle = new(1, 1);
    private volatile IXUsbDriver? driver;
    private volatile WasapiOutput? fallback;
    private bool disposed;

    public StudioOutput(StudioPlayers players)
        : this(players, () => new XUsbDriver(), _ => new WasapiOutput(players.FallbackProgram)) { }

    internal StudioOutput(StudioPlayers players, Func<IXUsbDriver> openDriver, Func<Player, WasapiOutput> createFallback)
    {
        this.players = players;
        this.openDriver = openDriver;
        this.createFallback = createFallback;
    }

    public OutputMode Mode => driver?.IsOnline == true ? OutputMode.XUsb
        : fallback?.IsOnline == true ? OutputMode.Wasapi : OutputMode.Offline;

    public Task StartAsync(bool wasapiOnly, CancellationToken token) => Task.Run(async () =>
    {
        await lifecycle.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Mode != OutputMode.Offline)
                return;

            Close();
            if (!wasapiOnly && TryStartDriver(token))
                return;

            token.ThrowIfCancellationRequested();
            fallback = createFallback(players[PlayerId.DeckA]);
            try
            {
                await fallback.StartAsync(token).ConfigureAwait(false);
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
            // Missing, busy or incompatible ASIO driver. The UI reports WASAPI.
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
        if (driver == null && fallback == null)
            return;
        players.SetRundownLaunch(null);

        driver?.Dispose();
        driver = null;
        fallback?.Dispose();
        fallback = null;
        players.PauseAll();
    }

    public ValueTask DisposeAsync() => new(StopAsync(true, CancellationToken.None));
}

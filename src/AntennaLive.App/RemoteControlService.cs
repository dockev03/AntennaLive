using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using AntennaLive.Remote;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum RemoteStatus { Disabled, Starting, Listening, PortBusy, Failed, InvalidSettings }

/// <summary>
/// Ouvre et ferme le serveur de la télécommande selon le réglage (ANI-10, ADR-76). Désactivé, aucun port n'est ouvert. Une
/// panne se voit au voyant, se retente toutes les 30 s et n'a aucun effet sur l'antenne.
/// </summary>
internal sealed class RemoteControlService(RemotePreferences preferences, RemoteAccess access, RemoteStudioBridge studio,
    TimeProvider time, ILogger<RemoteControlService> logger) : BackgroundService
{
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    /// <summary>Relecture des accès : une page supprimée au studio coupe sa tablette dans ce délai.</summary>
    internal static readonly TimeSpan ReloadDelay = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim changed = new(0, 1);
    private int status;

    public RemoteStatus Status => (RemoteStatus)Volatile.Read(ref status);
    /// <summary>Empreinte du certificat servi, vide si rien n'écoute.</summary>
    public string Fingerprint { get; private set; } = "";
    public int Port { get; private set; }
    public event Action? StatusChanged;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        preferences.Changed += Wake;
        RemoteServer? server = null;
        X509Certificate2? certificate = null;
        try
        {
            while (true)
            {
                var settings = preferences.Current;
                if (server is not null && (!settings.Enabled || settings.Port != Port))
                    await CloseAsync().ConfigureAwait(false);
                if (preferences.LoadFailed)
                    SetStatus(RemoteStatus.InvalidSettings);
                else if (!settings.Enabled)
                    SetStatus(RemoteStatus.Disabled);
                else if (server is null)
                    await OpenAsync(settings.Port).ConfigureAwait(false);
                else
                    await ReloadAsync().ConfigureAwait(false);

                var delay = server is not null ? ReloadDelay : settings.Enabled ? RetryDelay : Timeout.InfiniteTimeSpan;
                await WaitAsync(delay, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            preferences.Changed -= Wake;
            await CloseAsync().ConfigureAwait(false);
        }

        async Task OpenAsync(int port)
        {
            SetStatus(RemoteStatus.Starting);
            try
            {
                await access.ReloadAsync(stoppingToken).ConfigureAwait(false);
                certificate = await preferences.GetCertificateAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
                server = await RemoteServer.StartAsync(port, certificate, studio, access, CultureInfo.CurrentUICulture, logger,
                    stoppingToken).ConfigureAwait(false);
                Port = port;
                Fingerprint = RemoteCertificate.Fingerprint(certificate);
                logger.LogInformation("Télécommande : écoute sur le port {Port}", port);
                SetStatus(RemoteStatus.Listening);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Télécommande : {ErrorType}", error.GetType().Name);
                await CloseAsync().ConfigureAwait(false);
                SetStatus(error is IOException or SocketException ? RemoteStatus.PortBusy : RemoteStatus.Failed);
            }
        }

        async Task CloseAsync()
        {
            if (server is not null)
                await server.DisposeAsync().ConfigureAwait(false);
            server = null;
            certificate?.Dispose();
            certificate = null;
            Fingerprint = "";
        }

        async Task ReloadAsync()
        {
            try
            {
                await access.ReloadAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Télécommande : accès non relus, {ErrorType}", error.GetType().Name);
            }
        }
    }

    private async Task WaitAsync(TimeSpan delay, CancellationToken token)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(token);
        var woken = changed.WaitAsync(ended.Token);
        await Task.WhenAny(woken, Task.Delay(delay, time, ended.Token)).ConfigureAwait(false);
        await ended.CancelAsync().ConfigureAwait(false);
        await woken.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        token.ThrowIfCancellationRequested();
    }

    private void Wake()
    {
        try { changed.Release(); }
        catch (SemaphoreFullException) { } // Un réveil est déjà en attente.
    }

    private void SetStatus(RemoteStatus updated)
    {
        if (Interlocked.Exchange(ref status, (int)updated) != (int)updated)
            StatusChanged?.Invoke();
    }
}

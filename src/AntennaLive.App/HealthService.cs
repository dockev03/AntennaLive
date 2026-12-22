using System.IO;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using AntennaLive.Remote;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>
/// Ouvre et ferme le point de santé selon le réglage (INS-14, ADR-83). Désactivé, aucun port n'est ouvert. Une panne se voit au
/// voyant, se retente toutes les 30 s et n'a aucun effet sur l'antenne. Le certificat est celui de la télécommande.
/// </summary>
internal sealed class HealthService(HealthPreferences preferences, RemotePreferences certificates, HealthBoard board,
    TimeProvider time, ILogger<HealthService> logger) : BackgroundService
{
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
        HealthServer? server = null;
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

                var delay = server is null && settings.Enabled ? RemoteControlService.RetryDelay : Timeout.InfiniteTimeSpan;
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
                certificate = await certificates.GetCertificateAsync(time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
                server = await HealthServer.StartAsync(port, certificate, board, () => preferences.Current.TokenHash, stoppingToken)
                    .ConfigureAwait(false);
                Port = port;
                Fingerprint = RemoteCertificate.Fingerprint(certificate);
                logger.LogInformation("Supervision : écoute sur le port {Port}", port);
                SetStatus(RemoteStatus.Listening);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Supervision : {ErrorType}", error.GetType().Name);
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

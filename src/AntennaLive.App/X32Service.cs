using AntennaLive.Integrations.X32;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>
/// Fait vivre la liaison X32 (X32-01) en tâche de fond selon les réglages. Aucune erreur n'en sort : elle arrêterait l'hôte.
/// </summary>
internal sealed class X32Service(IX32Console console, X32Preferences preferences, TimeProvider clock, ILogger<X32Service> logger)
    : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private readonly Lock gate = new();
    private CancellationTokenSource? current;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        console.StateChanged += LogState;
        preferences.ConnectionChanged += Restart;
        try
        {
            await LoadAsync(stoppingToken).ConfigureAwait(false);
            while (!stoppingToken.IsCancellationRequested)
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            preferences.ConnectionChanged -= Restart;
            console.StateChanged -= LogState;
        }
    }

    private async Task LoadAsync(CancellationToken token)
    {
        try
        {
            bool connection = await preferences.LoadConnectionAsync(token).ConfigureAwait(false);
            bool channels = await preferences.LoadChannelsAsync(token).ConfigureAwait(false);
            if (!connection || !channels)
                logger.LogWarning("X32 : réglage enregistré invalide, valeurs par défaut conservées.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning("X32 : réglages illisibles ({ErrorType}).", error.GetType().Name);
        }
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        // Publié avant la lecture des réglages : un changement survenu entre les deux relance bien la liaison.
        lock (gate)
            current = run;
        try
        {
            if (preferences.Enabled)
                await console.RunAsync(preferences.Address, run.Token).ConfigureAwait(false);
            else
                await Task.Delay(Timeout.InfiniteTimeSpan, run.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogWarning("X32 : liaison interrompue ({ErrorType}), nouvel essai.", error.GetType().Name);
            await Task.Delay(RetryDelay, clock, stoppingToken).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
                current = null;
        }
    }

    private void Restart()
    {
        lock (gate)
            current?.Cancel();
    }

    private void LogState()
    {
        var state = console.State;
        logger.LogInformation("X32 : {Status} {EndPoint}", state.Status, state.EndPoint);
    }
}

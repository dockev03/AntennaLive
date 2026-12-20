using AntennaLive.Data;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Enregistrement automatique du conducteur ouvert (CON-16). Les modifications rapprochées sont groupées, les écritures se
/// suivent dans l'ordre et un échec est réessayé. À utiliser depuis le thread de l'interface ; l'écriture n'y passe jamais.
/// </summary>
internal sealed class RundownAutosave(Func<long, IReadOnlyList<RundownItem>, Task<bool>> save,
    Func<IReadOnlyList<RundownItem>> snapshot, TimeSpan delay, TimeSpan retryDelay)
{
    private readonly CancellationTokenSource closing = new();
    private Task<bool> lastWrite = Task.FromResult(true);
    private long? target;
    private bool dirty;
    private bool running;
    private bool failing;
    private bool held;

    /// <summary>
    /// Répétition (CON-26) : rien n'est écrit tant que l'enregistrement est suspendu, et ce qui change pendant ce temps est
    /// oublié. Le conducteur en base reste celui d'avant la répétition.
    /// </summary>
    public bool Held
    {
        get => held;
        set
        {
            held = value;
            dirty = false;
        }
    }

    /// <summary>Résultat de chaque écriture : vrai si le conducteur est à jour en base.</summary>
    public event Action<bool>? Saved;

    public void Changed()
    {
        if (target is null || held || closing.IsCancellationRequested)
            return;
        dirty = true;
        if (!running)
            _ = RunAsync();
    }

    /// <summary>Écrit tout de suite ce qui ne l'est pas encore. Faux si le conducteur n'a pas pu être enregistré.</summary>
    public async Task<bool> FlushAsync() => dirty ? await WriteAsync() : await lastWrite || !failing;

    /// <summary>Passe à un autre conducteur. Les lignes de l'ancien doivent encore être en place : elles sont lues ici.</summary>
    public void Switch(long id)
    {
        if (dirty && target is { } old)
            Enqueue(old);
        dirty = failing = false;
        target = id;
    }

    /// <summary>À la fermeture : termine les écritures, sans retenir l'application plus longtemps que <paramref name="limit"/>.</summary>
    public void Close(TimeSpan limit)
    {
        if (closing.IsCancellationRequested)
            return;
        closing.Cancel();
        if (dirty && target is { } id)
            Enqueue(id);
        if (!lastWrite.Wait(limit))
            Log.Warning("Conducteur : dernier enregistrement non terminé à la fermeture");
    }

    private async Task RunAsync()
    {
        running = true;
        try
        {
            while (dirty)
            {
                await Task.Delay(failing ? retryDelay : delay, closing.Token);
                if (dirty)
                    await WriteAsync();
            }
        }
        catch (OperationCanceledException) { }
        finally { running = false; }
    }

    private async Task<bool> WriteAsync()
    {
        long id = target!.Value;
        dirty = false;
        bool saved = await Enqueue(id);
        if (id != target)
            return saved; // Un autre conducteur a été ouvert pendant l'écriture.
        failing = !saved;
        if (!saved)
            Changed();
        Saved?.Invoke(saved);
        return saved;
    }

    private Task<bool> Enqueue(long id) => lastWrite = WriteAfterAsync(lastWrite, id, snapshot());

    private async Task<bool> WriteAfterAsync(Task previous, long id, IReadOnlyList<RundownItem> items)
    {
        await previous.ConfigureAwait(false);
        try
        {
            if (await save(id, items).ConfigureAwait(false))
                return true;
            Log.Warning("Conducteur non enregistré : il n'existe plus en base");
        }
        catch (Exception error)
        {
            Log.Warning("Conducteur non enregistré : {ErrorType}", error.GetType().Name);
        }
        return false;
    }
}

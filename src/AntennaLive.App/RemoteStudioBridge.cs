using AntennaLive.Remote;

namespace AntennaLive.App;

internal sealed record RemoteCommand(bool Start, long PageId, int Row, int Column, long MediaId);

/// <summary>
/// Passage entre le serveur web et l'interface (ADR-76). L'état se lit dans un instantané immuable ; une commande est
/// confiée au thread de l'interface, comme un appui sur le cart wall, et abandonnée si elle n'a pas démarré en une seconde.
/// Rien n'atteint directement le moteur audio.
/// </summary>
internal sealed class RemoteStudioBridge(TimeProvider time) : IRemoteStudio
{
    public static readonly TimeSpan CommandLimit = TimeSpan.FromSeconds(1);

    /// <summary>Exécute l'action sur le thread de l'interface, sauf si le jeton est annulé avant son tour.</summary>
    internal delegate Task<RemoteResult> Post(Func<Task<RemoteResult>> action, CancellationToken token);

    private sealed record Target(Post Post, Func<RemoteCommand, CancellationToken, Task<RemoteResult>> Execute);

    private RemoteSnapshot snapshot = RemoteSnapshot.Empty;
    private Target? target;

    public RemoteSnapshot Snapshot => Volatile.Read(ref snapshot);

    public void Publish(RemoteSnapshot state) => Volatile.Write(ref snapshot, state);

    public void Attach(Post post, Func<RemoteCommand, CancellationToken, Task<RemoteResult>> execute) =>
        Volatile.Write(ref target, new Target(post, execute));

    public void Detach()
    {
        Volatile.Write(ref target, null);
        Publish(RemoteSnapshot.Empty);
    }

    public Task<RemoteResult> PressAsync(long pageId, int row, int column, long mediaId, CancellationToken token) =>
        RunAsync(new RemoteCommand(true, pageId, row, column, mediaId), token);

    public Task<RemoteResult> StopAsync(long pageId, int row, int column, long mediaId, CancellationToken token) =>
        RunAsync(new RemoteCommand(false, pageId, row, column, mediaId), token);

    private async Task<RemoteResult> RunAsync(RemoteCommand command, CancellationToken token)
    {
        if (Volatile.Read(ref target) is not { } studio)
            return RemoteResult.Refused;
        using var limit = new CancellationTokenSource(CommandLimit, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, token);
        try
        {
            return await studio.Post(() => linked.IsCancellationRequested
                ? Task.FromResult(RemoteResult.Late) : studio.Execute(command, linked.Token), linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return RemoteResult.Late;
        }
    }
}

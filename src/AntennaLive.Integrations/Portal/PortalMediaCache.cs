using System.Security.Cryptography;

namespace AntennaLive.Integrations.Portal;

public enum PortalCopy
{
    Ready,
    /// <summary>Empreinte différente de celle du plan : le fichier est détruit, jamais joué.</summary>
    BadHash,
    /// <summary>Pas encore copié : réseau, portail ou disque. La partie reçue est gardée pour reprendre.</summary>
    Unavailable,
    Unauthorized
}

/// <summary>
/// Copies locales des sons du plan. Un son n'est jouable (<see cref="PlayablePath"/>) qu'après contrôle de son
/// <c>sha256</c> : reçu dans un fichier <c>.part</c>, contrôlé, puis renommé. Jamais appelé depuis le thread audio.
/// </summary>
public sealed class PortalMediaCache(string directory)
{
    private const long MaxBytes = 1024L * 1024 * 1024;
    private static readonly string[] Extensions = [".mp3", ".wav", ".flac", ".aac", ".ogg"];
    internal static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

    private readonly object gate = new();
    private readonly Dictionary<Guid, (string Path, string Sha256)> verified = [];
    private readonly Dictionary<Guid, int> pins = [];

    /// <summary>Chemin d'une copie contrôlée, ou nul.</summary>
    public string? PlayablePath(PortalMedia media)
    {
        lock (gate)
        {
            return verified.TryGetValue(media.Id, out var copy) && copy.Sha256 == media.Sha256 && File.Exists(copy.Path)
                ? copy.Path : null;
        }
    }

    /// <summary>Retient des copies pendant leur lecture : la purge les laisse en place jusqu'à la libération.</summary>
    public IDisposable Pin(IEnumerable<Guid> ids)
    {
        var held = ids.ToArray();
        lock (gate)
        {
            foreach (var id in held)
                pins[id] = pins.GetValueOrDefault(id) + 1;
        }
        return new Release(this, held);
    }

    /// <summary>Contrôle une copie déjà sur le disque, sans réseau.</summary>
    public async Task<bool> VerifyAsync(PortalMedia media, CancellationToken token)
    {
        if (PlayablePath(media) is not null)
            return true;
        foreach (var extension in Extensions)
        {
            string path = Path.Combine(directory, media.Id.ToString("D") + extension);
            if (!File.Exists(path))
                continue;
            if (await HashMatchesAsync(path, media.Sha256, token).ConfigureAwait(false))
            {
                Accept(media, path);
                return true;
            }
            File.Delete(path);
        }
        return false;
    }

    /// <summary>Copie un son, en reprenant par <c>Range</c> ce qui a déjà été reçu.</summary>
    public async Task<PortalCopy> CopyAsync(PortalClient client, Uri address, string secret, PortalMedia media,
        CancellationToken token)
    {
        if (await VerifyAsync(media, token).ConfigureAwait(false))
            return PortalCopy.Ready;
        Directory.CreateDirectory(directory);
        string id = media.Id.ToString("D");
        string? part = Extensions.Select(e => Path.Combine(directory, id + e + ".part")).FirstOrDefault(File.Exists);
        // Arrêt entre la fin de la réception et le renommage : la partie est déjà complète.
        if (part is not null && await HashMatchesAsync(part, media.Sha256, token).ConfigureAwait(false))
            return Promote(media, part);

        long offset = part is null ? 0 : new FileInfo(part).Length;
        using var download = await client.MediaAsync(address, secret, media.Id, offset, token).ConfigureAwait(false);
        if (download.Status != PortalCall.Ok)
        {
            if (download.Partial && part is not null)
                File.Delete(part);
            return download.Status == PortalCall.Unauthorized ? PortalCopy.Unauthorized : PortalCopy.Unavailable;
        }
        if (download.Extension is not { } extension)
            return PortalCopy.Unavailable;

        string target = Path.Combine(directory, id + extension + ".part");
        if (part is not null && part != target)
        {
            File.Delete(part);
            if (download.Partial)
                return PortalCopy.Unavailable;
        }
        if (!await ReceiveAsync(download.Content, target, download.Partial, token).ConfigureAwait(false))
            return PortalCopy.Unavailable;
        if (await HashMatchesAsync(target, media.Sha256, token).ConfigureAwait(false))
            return Promote(media, target);
        File.Delete(target);
        return PortalCopy.BadHash;
    }

    /// <summary>Supprime les copies qu'aucun élément du plan gardé n'utilise, sauf celles en cours de lecture.</summary>
    public void Purge(IReadOnlySet<Guid> keep)
    {
        if (!Directory.Exists(directory))
            return;
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            string name = Path.GetFileName(path);
            int dot = name.IndexOf('.');
            if (dot < 0 || !Guid.TryParseExact(name[..dot], "D", out var id) || keep.Contains(id))
                continue;
            lock (gate)
            {
                if (pins.ContainsKey(id))
                    continue;
                verified.Remove(id);
                try
                {
                    File.Delete(path);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Fichier encore ouvert : la purge suivante le reprendra.
                }
            }
        }
    }

    private PortalCopy Promote(PortalMedia media, string part)
    {
        string path = part[..^".part".Length];
        File.Move(part, path, overwrite: true);
        Accept(media, path);
        return PortalCopy.Ready;
    }

    private void Accept(PortalMedia media, string path)
    {
        lock (gate)
            verified[media.Id] = (path, media.Sha256);
    }

    private static async Task<bool> ReceiveAsync(Stream source, string path, bool append, CancellationToken token)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            await using var file = new FileStream(path, append ? FileMode.Append : FileMode.Create, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous);
            var buffer = new byte[65536];
            while (true)
            {
                idle.CancelAfter(IdleTimeout);
                int read = await source.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                if (read == 0)
                    break;
                if (file.Length + read > MaxBytes)
                    return false;
                await file.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }
            file.Flush(flushToDisk: true);
            return true;
        }
        catch (Exception error) when (error is IOException or HttpRequestException or OperationCanceledException &&
            !token.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<bool> HashMatchesAsync(string path, string sha256, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash) == sha256;
    }

    private sealed class Release(PortalMediaCache cache, Guid[] ids) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) != 0)
                return;
            lock (cache.gate)
            {
                foreach (var id in ids)
                {
                    if (--cache.pins[id] == 0)
                        cache.pins.Remove(id);
                }
            }
        }
    }
}

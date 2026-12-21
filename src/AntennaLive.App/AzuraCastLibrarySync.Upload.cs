using System.IO;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.AzuraCast;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>Sort d'un titre envoyé vers AzuraCast (AZC-10).</summary>
internal enum AzuraCastSendState
{
    NotSent, Sending, Sent, Linked, AlreadyThere, Conflict, Missing, Unsupported, Rejected, TagsFailed, Unverified, Failed
}

internal sealed record AzuraCastSendReport(LibrarySyncStatus Status, IReadOnlyDictionary<long, AzuraCastSendState> Results);

/// <summary>
/// Envoi des médias vers AzuraCast (AZC-10, ADR-78), sous le même verrou et la même coupure en direct que la
/// synchronisation. La liste est lue avant (un chemin existant serait écrasé) puis relue après : un titre n'est rattaché
/// qu'une fois retrouvé au chemin attendu, à la bonne durée, avec les tags du poste.
/// </summary>
internal sealed partial class AzuraCastLibrarySync
{
    internal const int UploadChunkSize = 2 * 1024 * 1024;
    internal static readonly TimeSpan UploadTimeout = TimeSpan.FromSeconds(90);

    private sealed record Pending(MediaItem Item, string Target, bool Uploaded);

    public async Task<AzuraCastSendReport> SendAsync(IReadOnlyList<long> mediaIds, Action<long, AzuraCastSendState>? progress,
        CancellationToken cancellationToken)
    {
        var results = mediaIds.Distinct().ToDictionary(id => id, _ => AzuraCastSendState.NotSent);
        var pending = new List<Pending>();
        void Set(long id, AzuraCastSendState state)
        {
            results[id] = state;
            progress?.Invoke(id, state);
        }

        var status = await RunAsync(token => SendCoreAsync([.. results.Keys], pending, Set, token), refused => refused,
            cancellationToken).ConfigureAwait(false);

        // Coupure ou erreur en cours de lot : ne rien laisser « en cours », ni annoncer un envoi non vérifié.
        foreach (var item in pending.Where(entry => results[entry.Item.Id] is AzuraCastSendState.NotSent or AzuraCastSendState.Sending))
            Set(item.Item.Id, AzuraCastSendState.Unverified);
        foreach (long id in results.Where(pair => pair.Value == AzuraCastSendState.Sending).Select(pair => pair.Key).ToList())
            Set(id, AzuraCastSendState.NotSent);
        logger.LogInformation("Envoi AzuraCast : {Count} titres demandés, {Sent} envoyés, état {Status}", results.Count,
            results.Values.Count(state => state == AzuraCastSendState.Sent), status);
        return new(status, results);
    }

    private async Task<LibrarySyncStatus> SendCoreAsync(IReadOnlyList<long> ids, List<Pending> pending,
        Action<long, AzuraCastSendState> set, CancellationToken token)
    {
        var settings = integrations.Current;
        if (!settings.AzuraCastEnabled || !settings.AzuraCastOrDefault.IsConfigured)
            return Finish(LibrarySyncStatus.NotConfigured);
        var azura = settings.AzuraCastOrDefault;
        if (integrations.ReadAzuraCastKey(azura) is not { Length: > 0 } key)
            return Finish(LibrarySyncStatus.Unauthorized);

        var (read, listed) = await ReadListAsync(azura, token).ConfigureAwait(false);
        if (read != AzuraCastFetchStatus.Ok)
            return Finish(StatusOf(read));
        await StoreListAsync(azura.Station, listed, token).ConfigureAwait(false);
        var rows = (await remote.ListAsync(azura.Station, token).ConfigureAwait(false)).Where(row => !row.Removed).ToList();
        var byPath = ByPath(rows);
        var linked = rows.Where(row => row.MediaId is not null).Select(row => row.MediaId!.Value).ToHashSet();
        var items = (await media.FindAsync(ids, token).ConfigureAwait(false)).ToDictionary(item => item.Id);

        var library = preferences.Current;
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stopped = AzuraCastFetchStatus.Ok;
        foreach (long id in ids)
        {
            token.ThrowIfCancellationRequested();
            if (!items.TryGetValue(id, out var item))
            {
                set(id, AzuraCastSendState.Failed);
                continue;
            }
            if (linked.Contains(id))
            {
                set(id, AzuraCastSendState.AlreadyThere);
                continue;
            }
            if (!File.Exists(item.Path))
            {
                set(id, AzuraCastSendState.Missing);
                continue;
            }
            long size = new FileInfo(item.Path).Length;
            if (!AzuraCastLibraryRules.IsAudio(item.Path) || size is 0 or > MaxDownloadBytes)
            {
                set(id, AzuraCastSendState.Unsupported);
                continue;
            }
            // Fichier venu du dossier de la médiathèque AzuraCast : déjà là-bas sous son propre chemin.
            if (Mirrored(library.Folder, item.Path) is { } mirrored && byPath.TryGetValue(mirrored, out var source) &&
                source.MediaId is null && AzuraCastUploadRules.SameLength(item.Duration, source.LengthTicks) &&
                await remote.LinkAsync(source.Id, id, token).ConfigureAwait(false))
            {
                byPath[mirrored] = source with { MediaId = id };
                set(id, AzuraCastSendState.Linked);
                continue;
            }

            string name = AzuraCastUploadRules.FileName(item.Artist, item.Title, item.Path, id);
            string target = library.UploadFolderOrDefault + "/" + name;
            bool exists = byPath.TryGetValue(target, out var other);
            if (!claimed.Add(target) ||
                exists && (other!.MediaId is not null || !AzuraCastUploadRules.SameLength(item.Duration, other.LengthTicks)))
            {
                set(id, AzuraCastSendState.Conflict);
                continue;
            }
            if (exists)
            {
                pending.Add(new(item, target, false));
                continue;
            }

            set(id, AzuraCastSendState.Sending);
            var (sent, lastChunk) = await UploadAsync(azura, key, library.UploadFolderOrDefault, name, item.Path, token)
                .ConfigureAwait(false);
            // Le dernier morceau resté sans réponse a pu créer le fichier : la relecture tranche.
            if (sent == AzuraCastUploadStatus.Ok || lastChunk && sent == AzuraCastUploadStatus.Unreachable)
                pending.Add(new(item, target, true));
            else if (sent == AzuraCastUploadStatus.Rejected)
                set(id, AzuraCastSendState.Rejected);
            else
            {
                set(id, AzuraCastSendState.Failed);
                if (sent != AzuraCastUploadStatus.InvalidResponse)
                {
                    stopped = sent switch
                    {
                        AzuraCastUploadStatus.Unauthorized => AzuraCastFetchStatus.Unauthorized,
                        AzuraCastUploadStatus.NotFound => AzuraCastFetchStatus.NotFound,
                        AzuraCastUploadStatus.ServerError => AzuraCastFetchStatus.ServerError,
                        _ => AzuraCastFetchStatus.Unreachable
                    };
                    break;
                }
            }
        }

        if (pending.Count > 0)
        {
            var verified = await VerifyAsync(azura, key, pending, set, token).ConfigureAwait(false);
            if (stopped == AzuraCastFetchStatus.Ok)
                stopped = verified;
        }
        if (stopped != AzuraCastFetchStatus.Ok)
            return Finish(StatusOf(stopped));
        Publish(Snapshot with { Status = LibrarySyncStatus.Idle });
        return LibrarySyncStatus.Done;
    }

    private async Task<(AzuraCastUploadStatus Status, bool LastChunk)> UploadAsync(AzuraCastSettings azura, string key,
        string folder, string name, string path, CancellationToken token)
    {
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            long size = file.Length;
            int total = (int)((size + UploadChunkSize - 1) / UploadChunkSize);
            string identifier = "antennalive-" + Guid.NewGuid().ToString("N");
            var buffer = new byte[(int)Math.Min(size, UploadChunkSize)];
            for (int number = 1; number <= total; number++)
            {
                int length = (int)Math.Min(UploadChunkSize, size - file.Position);
                await file.ReadExactlyAsync(buffer.AsMemory(0, length), token).ConfigureAwait(false);
                var chunk = new AzuraCastUploadChunk(identifier, folder, name, number, total, UploadChunkSize, size,
                    buffer.AsMemory(0, length));
                var status = await WithTimeoutAsync(UploadTimeout, attempt => client.UploadChunkAsync(azura.Endpoint!,
                    azura.Station, key, chunk, attempt), AzuraCastUploadStatus.Unreachable, token).ConfigureAwait(false);
                if (status != AzuraCastUploadStatus.Ok)
                {
                    logger.LogWarning("Envoi AzuraCast : morceau {Number}/{Total} refusé ({Status})", number, total, status);
                    return (status, number == total);
                }
            }
            return (AzuraCastUploadStatus.Ok, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Envoi AzuraCast : fichier illisible sur le poste ({ErrorType})", error.GetType().Name);
            return (AzuraCastUploadStatus.InvalidResponse, false);
        }
    }

    /// <summary>Relit la liste, écrit les tags du poste puis rattache : sans eux, la synchro remettrait ceux du fichier.</summary>
    private async Task<AzuraCastFetchStatus> VerifyAsync(AzuraCastSettings azura, string key, List<Pending> pending,
        Action<long, AzuraCastSendState> set, CancellationToken token)
    {
        var (read, listed) = await ReadListAsync(azura, token).ConfigureAwait(false);
        if (read != AzuraCastFetchStatus.Ok)
        {
            foreach (var entry in pending)
                set(entry.Item.Id, AzuraCastSendState.Unverified);
            return read;
        }
        await StoreListAsync(azura.Station, listed, token).ConfigureAwait(false);
        var byPath = ByPath(await remote.ListAsync(azura.Station, token).ConfigureAwait(false));
        foreach (var (item, target, uploaded) in pending)
        {
            token.ThrowIfCancellationRequested();
            if (!byPath.TryGetValue(target, out var row) || row.Removed ||
                !AzuraCastUploadRules.SameLength(item.Duration, row.LengthTicks))
            {
                set(item.Id, AzuraCastSendState.Unverified);
                continue;
            }
            var tags = new AzuraCastTags(item.Title, item.Artist, item.Album, item.Genre);
            var written = await WithTimeoutAsync(PageTimeout, attempt => client.UpdateMediaTagsAsync(azura.Endpoint!,
                azura.Station, key, row.RemoteId, tags, attempt), AzuraCastFetchStatus.Unreachable, token).ConfigureAwait(false);
            if (written != AzuraCastFetchStatus.Ok || !await remote.LinkAsync(row.Id, item.Id, token).ConfigureAwait(false))
            {
                set(item.Id, AzuraCastSendState.TagsFailed);
                continue;
            }
            // La copie locale reprend les tags écrits : la prochaine synchro ne remettra pas les anciens.
            listed = [.. listed.Select(entry => entry.UniqueId != row.UniqueId ? entry : entry with
            {
                Title = tags.Title, Artist = tags.Artist ?? entry.Artist, Album = tags.Album ?? entry.Album,
                Genre = tags.Genre ?? entry.Genre
            })];
            set(item.Id, uploaded ? AzuraCastSendState.Sent : AzuraCastSendState.Linked);
        }
        await StoreListAsync(azura.Station, listed, token).ConfigureAwait(false);
        return AzuraCastFetchStatus.Ok;
    }

    private static Dictionary<string, AzuraCastMediaRow> ByPath(IEnumerable<AzuraCastMediaRow> rows) => rows
        .Where(row => !row.Removed)
        .GroupBy(row => row.Path, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Chemin AzuraCast d'un fichier rangé sous le dossier local de synchronisation, sinon null.</summary>
    private static string? Mirrored(string folder, string path)
    {
        if (folder.Length == 0)
            return null;
        string relative = Path.GetRelativePath(folder, path);
        return Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal)
            ? null
            : relative.Replace('\\', '/');
    }
}

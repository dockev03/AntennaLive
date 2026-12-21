using System.IO;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

internal enum LibrarySyncStatus
{
    Idle, Running, Done, OnAir, Busy, NotConfigured, NoFolder, Unauthorized, StationNotFound, Unreachable, Failed
}

/// <summary>Bilan d'une synchronisation : titres nouveaux et retirés côté AzuraCast, rattachés, mis à jour, trouvés, absents.</summary>
internal sealed record LibrarySyncReport(int Added, int Removed, int Linked, int Updated, int Found, int Missing);

/// <summary>Bilan d'un import : titres rattachés, dont téléchargés, et échecs.</summary>
internal sealed record LibraryImportReport(LibrarySyncStatus Status, int Imported = 0, int Downloaded = 0, int Failed = 0);

internal sealed record LibrarySyncSnapshot(LibrarySyncStatus Status, DateTimeOffset? LastSync, LibrarySyncReport? Report,
    bool Pending)
{
    public static readonly LibrarySyncSnapshot Initial = new(LibrarySyncStatus.Idle, null, null, false);
}

/// <summary>
/// Synchronisation de la médiathèque AzuraCast (AZC-03, ADR-39). Lit toute la liste des fichiers, met à jour la copie
/// locale (<c>azuracast_media</c>), rattache les titres dont le fichier est déjà dans la médiathèque au même chemin, puis
/// reporte tags et cues sur les titres rattachés (cues : marqueurs vides seulement). Import, téléchargement, rattachement et
/// fusion passent par le même verrou : une seule opération à la fois. Rien ne part en direct (<see cref="StudioAir"/>) et
/// une opération en cours s'arrête dès la prise d'antenne ou le départ d'un titre ; un créneau du planning tombé pendant le
/// direct part après. Tout tourne hors de l'interface et du moteur audio ; une panne n'a d'effet que sur l'affichage.
/// </summary>
internal sealed partial class AzuraCastLibrarySync : BackgroundService
{
    internal static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(15);
    internal static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);
    internal const long MaxDownloadBytes = 2L * 1024 * 1024 * 1024;

    private readonly IntegrationPreferences integrations;
    private readonly AzuraCastLibraryPreferences preferences;
    private readonly IAzuraCastClient client;
    private readonly AzuraCastMediaRepository remote;
    private readonly MediaRepository media;
    private readonly MediaImporter importer;
    private readonly StudioAir air;
    private readonly TimeProvider time;
    private readonly ILogger<AzuraCastLibrarySync> logger;
    private readonly SemaphoreSlim busy = new(1, 1);
    private readonly Lock gate = new();
    private CancellationTokenSource? running;
    private DateTimeOffset lastCheck;
    private LibrarySyncSnapshot snapshot = LibrarySyncSnapshot.Initial;

    public AzuraCastLibrarySync(IntegrationPreferences integrations, AzuraCastLibraryPreferences preferences,
        IAzuraCastClient client, AzuraCastMediaRepository remote, MediaRepository media, MediaImporter importer, StudioAir air,
        TimeProvider time, ILogger<AzuraCastLibrarySync> logger)
    {
        this.integrations = integrations;
        this.preferences = preferences;
        this.client = client;
        this.remote = remote;
        this.media = media;
        this.importer = importer;
        this.air = air;
        this.time = time;
        this.logger = logger;
        lastCheck = time.GetUtcNow();
        air.Changed += StopOnAir;
        preferences.Changed += ResetSchedule;
    }

    public LibrarySyncSnapshot Snapshot => Volatile.Read(ref snapshot);
    public event Action? Changed;

    /// <summary>Station en cours, vide si AzuraCast n'est pas configuré.</summary>
    public string Station => integrations.Current.AzuraCastOrDefault.Station;

    public Task<LibrarySyncStatus> SyncAsync(CancellationToken cancellationToken) =>
        RunAsync(SyncCoreAsync, status => status, cancellationToken);

    /// <summary>Rattache les titres choisis, après téléchargement de ceux dont le fichier manque dans le dossier local.</summary>
    public Task<LibraryImportReport> ImportAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken) =>
        RunAsync(token => ImportCoreAsync(ids, token), status => new LibraryImportReport(status), cancellationToken);

    /// <summary>Rattache un titre AzuraCast à un fichier choisi sur le poste, ajouté à la médiathèque au besoin.</summary>
    public Task<LibrarySyncStatus> AttachFileAsync(long id, string path, CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            var found = await FindOrImportAsync(Path.GetFullPath(path), token).ConfigureAwait(false);
            return found.Count == 1 && await LinkAndApplyAsync(id, found[0], token).ConfigureAwait(false)
                ? LibrarySyncStatus.Done : LibrarySyncStatus.Failed;
        }, status => status, cancellationToken);

    /// <summary>Fusionne un titre AzuraCast avec un titre déjà dans la médiathèque : lien sans doublon.</summary>
    public Task<LibrarySyncStatus> MergeAsync(long id, long mediaId, CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            var found = await media.FindAsync([mediaId], token).ConfigureAwait(false);
            return found.Count == 1 && await LinkAndApplyAsync(id, found[0], token).ConfigureAwait(false)
                ? LibrarySyncStatus.Done : LibrarySyncStatus.Failed;
        }, status => status, cancellationToken);

    public Task<LibrarySyncStatus> DetachAsync(long id, CancellationToken cancellationToken) =>
        RunAsync(async token => await remote.LinkAsync(id, null, token).ConfigureAwait(false)
            ? LibrarySyncStatus.Done : LibrarySyncStatus.Failed, status => status, cancellationToken);

    public Task<LibrarySyncStatus> PurgeRemovedAsync(CancellationToken cancellationToken) =>
        RunAsync(async token =>
        {
            await remote.PurgeRemovedAsync(Station, token).ConfigureAwait(false);
            return LibrarySyncStatus.Done;
        }, status => status, cancellationToken);

    // Appelé par la boucle et directement par les tests déterministes.
    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        bool due;
        lock (gate)
        {
            due = LibrarySchedule.SlotPassed(preferences.Current, lastCheck, now, time.LocalTimeZone);
            lastCheck = now;
        }
        if (due && !Snapshot.Pending)
            Publish(Snapshot with { Pending = true });
        if (!Snapshot.Pending || air.IsOnAir)
            return;
        var status = await SyncAsync(cancellationToken).ConfigureAwait(false);
        // Reporté seulement si le direct a empêché ou coupé la synchronisation ; une panne attend le créneau suivant.
        if (status is not (LibrarySyncStatus.OnAir or LibrarySyncStatus.Busy))
            Publish(Snapshot with { Pending = false });
    }

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, Func<LibrarySyncStatus, T> refused,
        CancellationToken cancellationToken)
    {
        if (air.IsOnAir)
            return refused(LibrarySyncStatus.OnAir);
        if (!await busy.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            return refused(LibrarySyncStatus.Busy);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Volatile.Write(ref running, stop);
        try
        {
            if (air.IsOnAir) // Antenne prise entre le contrôle et l'armement de l'arrêt.
                return refused(LibrarySyncStatus.OnAir);
            Publish(Snapshot with { Status = LibrarySyncStatus.Running });
            var result = await operation(stop.Token).ConfigureAwait(false);
            if (Snapshot.Status == LibrarySyncStatus.Running)
                Publish(Snapshot with { Status = LibrarySyncStatus.Idle });
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Médiathèque AzuraCast : opération arrêtée par le direct");
            Publish(Snapshot with { Status = LibrarySyncStatus.OnAir });
            return refused(LibrarySyncStatus.OnAir);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && error is not OutOfMemoryException)
        {
            logger.LogWarning("Médiathèque AzuraCast : {ErrorType}", error.GetType().Name);
            Publish(Snapshot with { Status = LibrarySyncStatus.Failed });
            return refused(LibrarySyncStatus.Failed);
        }
        finally
        {
            Volatile.Write(ref running, null);
            busy.Release();
        }
    }

    private void StopOnAir()
    {
        if (air.IsOnAir)
            Volatile.Read(ref running)?.Cancel();
    }

    private void ResetSchedule()
    {
        lock (gate)
            lastCheck = time.GetUtcNow();
    }

    private async Task<LibrarySyncStatus> SyncCoreAsync(CancellationToken token)
    {
        var settings = integrations.Current;
        if (!settings.AzuraCastEnabled || !settings.AzuraCastOrDefault.IsConfigured)
            return Finish(LibrarySyncStatus.NotConfigured);
        var azura = settings.AzuraCastOrDefault;

        var (read, items) = await ReadListAsync(azura, token).ConfigureAwait(false);
        if (read != AzuraCastFetchStatus.Ok)
            return Finish(StatusOf(read));
        var stored = await StoreListAsync(azura.Station, items, token).ConfigureAwait(false);
        var (linked, updated, found, missing) = await ReconcileAsync(azura.Station, token).ConfigureAwait(false);
        var report = new LibrarySyncReport(stored.Added, stored.Removed, linked, updated, found, missing);
        logger.LogInformation("Médiathèque AzuraCast : {Count} titres lus, {Added} nouveaux, {Removed} retirés, {Linked} rattachés, " +
            "{Updated} mis à jour", stored.Added + stored.Kept, report.Added, report.Removed, report.Linked, report.Updated);
        Publish(new LibrarySyncSnapshot(LibrarySyncStatus.Done, time.GetUtcNow(), report, Snapshot.Pending));
        return LibrarySyncStatus.Done;
    }

    private Task<AzuraCastSnapshotResult> StoreListAsync(string station, IReadOnlyList<AzuraCastMediaItem> items,
        CancellationToken token) => remote.ReplaceSnapshotAsync(station,
        items.DistinctBy(item => item.UniqueId).Select(item => AzuraCastLibraryRules.ToRow(item, station)).ToList(),
        time.GetUtcNow(), token);

    /// <summary>Lecture complète de la liste : toutes les pages, ou la première panne.</summary>
    private async Task<(AzuraCastFetchStatus Status, List<AzuraCastMediaItem> Items)> ReadListAsync(AzuraCastSettings azura,
        CancellationToken token)
    {
        var items = new List<AzuraCastMediaItem>();
        int page = 1, pages = 1;
        do
        {
            var result = await WithTimeoutAsync(PageTimeout, attempt => client.GetMediaPageAsync(azura.Endpoint!, azura.Station,
                integrations.ReadAzuraCastKey(azura), page, attempt), new AzuraCastMediaPage(AzuraCastFetchStatus.Unreachable),
                token).ConfigureAwait(false);
            if (result is not { Status: AzuraCastFetchStatus.Ok, Items: { } rows })
            {
                logger.LogWarning("Médiathèque AzuraCast : lecture impossible ({Status})", result.Status);
                return (result.Status, items);
            }
            items.AddRange(rows);
            pages = Math.Min(result.TotalPages, AzuraCastMediaParser.MaxPages);
            page++;
        }
        while (page <= pages);
        return (AzuraCastFetchStatus.Ok, items);
    }

    /// <summary>
    /// Dédoublonnage : un titre déjà rattaché garde son lien ; sinon, un fichier présent dans le dossier local et déjà dans
    /// la médiathèque au même chemin est rattaché. Les titres rattachés reçoivent tags et cues.
    /// </summary>
    private async Task<(int Linked, int Updated, int Found, int Missing)> ReconcileAsync(string station, CancellationToken token)
    {
        var rows = (await remote.ListAsync(station, token).ConfigureAwait(false)).Where(row => !row.Removed).ToList();
        string folder = preferences.Current.Folder;
        var candidates = await Task.Run(() => rows.Where(row => row.MediaId is null)
            .Select(row => (Row: row, Path: AzuraCastLibraryRules.LocalPath(folder, row.Path)))
            .Where(pair => pair.Path is not null && File.Exists(pair.Path))
            .Select(pair => (pair.Row, Path: pair.Path!)).ToList(), token).ConfigureAwait(false);
        int missing = rows.Count(row => row.MediaId is null) - candidates.Count;

        var known = (await media.FindPathsAsync([.. candidates.Select(pair => pair.Path)], token).ConfigureAwait(false))
            .ToDictionary(item => item.Path.ToUpperInvariant());
        int linked = 0, found = 0;
        var apply = rows.Where(row => row.MediaId is not null).ToList();
        foreach (var (row, path) in candidates)
        {
            token.ThrowIfCancellationRequested();
            if (known.TryGetValue(path.ToUpperInvariant(), out var item) &&
                await remote.LinkAsync(row.Id, item.Id, token).ConfigureAwait(false))
            {
                linked++;
                apply.Add(row with { MediaId = item.Id });
            }
            else
                found++;
        }

        var items = (await media.FindAsync([.. apply.Select(row => row.MediaId!.Value)], token).ConfigureAwait(false))
            .ToDictionary(item => item.Id);
        int updated = 0;
        foreach (var row in apply)
        {
            token.ThrowIfCancellationRequested();
            if (items.TryGetValue(row.MediaId!.Value, out var item) && await ApplyAsync(row, item, token).ConfigureAwait(false))
                updated++;
        }
        return (linked, updated, found, missing);
    }

    private async Task<LibraryImportReport> ImportCoreAsync(IReadOnlyList<long> ids, CancellationToken token)
    {
        var settings = integrations.Current;
        if (!settings.AzuraCastEnabled || !settings.AzuraCastOrDefault.IsConfigured)
            return new(LibrarySyncStatus.NotConfigured);
        string folder = preferences.Current.Folder;
        if (folder.Length == 0)
            return new(LibrarySyncStatus.NoFolder);
        var azura = settings.AzuraCastOrDefault;

        int imported = 0, downloaded = 0, failed = 0;
        foreach (long id in ids)
        {
            token.ThrowIfCancellationRequested();
            var row = await remote.GetAsync(id, token).ConfigureAwait(false);
            string? path = row is { Removed: false } ? AzuraCastLibraryRules.LocalPath(folder, row.Path) : null;
            if (row is null || path is null)
            {
                failed++;
                continue;
            }
            if (!File.Exists(path))
            {
                var status = await DownloadAsync(azura, row, path, token).ConfigureAwait(false);
                if (status != AzuraCastFetchStatus.Ok)
                {
                    logger.LogWarning("Médiathèque AzuraCast : téléchargement impossible ({Status})", status);
                    failed++;
                    continue;
                }
                downloaded++;
            }
            var found = await FindOrImportAsync(path, token).ConfigureAwait(false);
            if (found.Count == 1 && await LinkAndApplyAsync(id, found[0], token).ConfigureAwait(false))
                imported++;
            else
                failed++;
        }
        return new(LibrarySyncStatus.Done, imported, downloaded, failed);
    }

    // Écrit dans un fichier « .part » renommé à la fin : un fichier coupé n'entre jamais dans la médiathèque.
    private async Task<AzuraCastFetchStatus> DownloadAsync(AzuraCastSettings azura, AzuraCastMediaRow row, string path,
        CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string partial = path + ".part";
        var status = AzuraCastFetchStatus.Unreachable;
        try
        {
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                status = await WithTimeoutAsync(DownloadTimeout, attempt => client.DownloadMediaAsync(azura.Endpoint!,
                    azura.Station, integrations.ReadAzuraCastKey(azura), row.RemoteId, file, MaxDownloadBytes, attempt),
                    AzuraCastFetchStatus.Unreachable, token).ConfigureAwait(false);
            }
            if (status == AzuraCastFetchStatus.Ok)
                File.Move(partial, path);
            return status;
        }
        finally
        {
            if (File.Exists(partial))
                File.Delete(partial);
        }
    }

    // Un fichier déjà dans la médiathèque n'est pas relu : sa relecture relancerait l'analyse.
    private async Task<List<MediaItem>> FindOrImportAsync(string path, CancellationToken token)
    {
        var found = await media.FindPathsAsync([path], token).ConfigureAwait(false);
        if (found.Count > 0)
            return found;
        await importer.ImportAsync([path], null, null, token).ConfigureAwait(false);
        return await media.FindPathsAsync([path], token).ConfigureAwait(false);
    }

    private async Task<bool> LinkAndApplyAsync(long id, MediaItem item, CancellationToken token)
    {
        if (!await remote.LinkAsync(id, item.Id, token).ConfigureAwait(false))
            return false;
        if (await remote.GetAsync(id, token).ConfigureAwait(false) is { } row)
            await ApplyAsync(row, item, token).ConfigureAwait(false);
        return true;
    }

    /// <summary>Tags d'AzuraCast (un champ vide côté AzuraCast garde la valeur locale) et cues dans les marqueurs vides.</summary>
    private async Task<bool> ApplyAsync(AzuraCastMediaRow row, MediaItem item, CancellationToken token)
    {
        bool changed = await media.UpdateTagsAsync(item.Id, row.Title, row.Artist ?? item.Artist, row.Album ?? item.Album,
            row.Genre ?? item.Genre, token).ConfigureAwait(false);
        var markers = AzuraCastLibraryRules.MergeCues(item.Markers, AzuraCastLibraryRules.Cues(row), item.Duration,
            row.LengthTicks is long length ? TimeSpan.FromTicks(length) : null);
        if (markers != item.Markers && await media.SaveMarkersAsync(item, markers, token).ConfigureAwait(false))
            changed = true;
        return changed;
    }

    private async Task<T> WithTimeoutAsync<T>(TimeSpan delay, Func<CancellationToken, Task<T>> request, T unreachable,
        CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(delay, time);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, token);
        try
        {
            return await request(attempt.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return unreachable;
        }
    }

    private LibrarySyncStatus Finish(LibrarySyncStatus status)
    {
        Publish(Snapshot with { Status = status });
        return status;
    }

    internal static LibrarySyncStatus StatusOf(AzuraCastFetchStatus status) => status switch
    {
        AzuraCastFetchStatus.Unauthorized => LibrarySyncStatus.Unauthorized,
        AzuraCastFetchStatus.NotFound => LibrarySyncStatus.StationNotFound,
        AzuraCastFetchStatus.Unreachable or AzuraCastFetchStatus.ServerError => LibrarySyncStatus.Unreachable,
        _ => LibrarySyncStatus.Failed
    };

    private void Publish(LibrarySyncSnapshot updated)
    {
        if (Interlocked.Exchange(ref snapshot, updated) != updated)
            Changed?.Invoke();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await TickAsync(stoppingToken).ConfigureAwait(false);
            await Task.Delay(Tick, time, stoppingToken).ConfigureAwait(false);
        }
    }

    public override void Dispose()
    {
        air.Changed -= StopOnAir;
        preferences.Changed -= ResetSchedule;
        busy.Dispose();
        base.Dispose();
    }
}

namespace AntennaLive.Integrations.AzuraCast;

/// <summary>Titre vu par AzuraCast : le titre seul peut manquer, le texte « Artiste - Titre » sert alors de titre.</summary>
public sealed record AzuraCastSong(string Title, string Artist);

/// <summary>
/// Extrait utile de <c>GET /api/nowplaying/{station}</c> (AZC-02, AZC-06). Les champs absents d'une version d'AzuraCast
/// restent nuls : rien n'est inventé.
/// </summary>
public sealed record AzuraCastNowPlaying(
    bool IsOnline,
    string? StationName,
    int? Listeners,
    AzuraCastSong? Current,
    DateTimeOffset? CurrentPlayedAt,
    TimeSpan? CurrentDuration,
    AzuraCastSong? Next,
    bool IsLive,
    string? StreamerName,
    DateTimeOffset? LiveSince);

public enum AzuraCastFetchStatus { Ok, Unauthorized, NotFound, ServerError, InvalidResponse, Unreachable }

public sealed record AzuraCastFetch(AzuraCastFetchStatus Status, AzuraCastNowPlaying? NowPlaying = null)
{
    public static AzuraCastFetch Success(AzuraCastNowPlaying nowPlaying) => new(AzuraCastFetchStatus.Ok, nowPlaying);
}

/// <summary>
/// Entrée de la grille AzuraCast (<c>GET /api/station/{station}/schedule</c>, entité <c>Api/StationSchedule</c>) : une
/// playlist ou un créneau de DJ (« streamer »), avec son début et sa fin (AZC-05).
/// </summary>
public sealed record AzuraCastScheduleEntry(string Type, string Name, DateTimeOffset Start, DateTimeOffset End, bool IsNow)
{
    public const string StreamerType = "streamer";
    public bool IsStreamer => string.Equals(Type, StreamerType, StringComparison.Ordinal);
}

public sealed record AzuraCastSchedule(AzuraCastFetchStatus Status, IReadOnlyList<AzuraCastScheduleEntry>? Entries = null)
{
    public static AzuraCastSchedule Success(IReadOnlyList<AzuraCastScheduleEntry> entries) => new(AzuraCastFetchStatus.Ok, entries);
}

/// <summary>
/// Titre du direct envoyé à AzuraCast ou à Icecast (AZC-04). Les textes sont nettoyés (caractères de contrôle retirés)
/// et coupés à <see cref="MaxText"/> caractères.
/// </summary>
public sealed record LiveMetadata
{
    public const int MaxText = 200;

    public LiveMetadata(string? title, string? artist)
    {
        Title = Clean(title);
        Artist = Clean(artist);
    }

    public string Title { get; }
    public string Artist { get; }
    public bool IsEmpty => Title.Length == 0 && Artist.Length == 0;

    /// <summary>Forme « Artiste - Titre » attendue par Icecast (<c>song</c>).</summary>
    public string Song => Artist.Length == 0 ? Title : Title.Length == 0 ? Artist : Artist + " - " + Title;

    private static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "";
        var kept = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return kept.Length <= MaxText ? kept : kept[..MaxText];
    }
}

/// <summary><see cref="Rejected"/> : reçu mais refusé par AzuraCast (fichier illisible), il reste stocké sur le serveur.</summary>
public enum AzuraCastUploadStatus { Ok, Unauthorized, NotFound, ServerError, InvalidResponse, Unreachable, Rejected }

/// <summary>Morceau numéro <see cref="Number"/> (à partir de 1) sur <see cref="Total"/> d'un fichier à envoyer.</summary>
public sealed record AzuraCastUploadChunk(string Identifier, string Directory, string FileName, int Number, int Total,
    int ChunkSize, long TotalSize, ReadOnlyMemory<byte> Data);

public sealed record AzuraCastTags(string Title, string? Artist, string? Album, string? Genre);

/// <summary>
/// Échanges REST avec AzuraCast. Une annulation (arrêt ou délai dépassé) remonte en <see cref="OperationCanceledException"/> ;
/// toute autre panne est rendue comme un statut, jamais comme une exception. La clé API, facultative pour la lecture,
/// ne figure dans aucun message ni journal.
/// </summary>
public interface IAzuraCastClient
{
    Task<AzuraCastFetch> GetNowPlayingAsync(Uri endpoint, string station, string? apiKey, CancellationToken cancellationToken);

    /// <summary>Grille de la station (AZC-05), lisible sans clé si l'API publique de la station est activée.</summary>
    Task<AzuraCastSchedule> GetScheduleAsync(Uri endpoint, string station, string? apiKey, CancellationToken cancellationToken);

    /// <summary>Titre du direct (AZC-04) par <c>POST /api/station/{station}/nowplaying/update</c> ; clé exigée par AzuraCast.</summary>
    Task<AzuraCastFetchStatus> UpdateMetadataAsync(Uri endpoint, string station, string apiKey, LiveMetadata metadata,
        CancellationToken cancellationToken);

    /// <summary>
    /// Une page de la médiathèque (AZC-03) par <c>GET /api/station/{station}/files</c>, numérotée à partir de 1. La clé doit
    /// porter le droit <i>Media</i> d'AzuraCast.
    /// </summary>
    Task<AzuraCastMediaPage> GetMediaPageAsync(Uri endpoint, string station, string? apiKey, int page,
        CancellationToken cancellationToken);

    /// <summary>
    /// Fichier audio entier d'un titre (<c>GET /api/station/{station}/file/{id}/play</c>), copié dans
    /// <paramref name="destination"/> sans tout garder en mémoire. Au-delà de <paramref name="maxBytes"/> : réponse invalide.
    /// </summary>
    Task<AzuraCastFetchStatus> DownloadMediaAsync(Uri endpoint, string station, string? apiKey, long remoteId,
        Stream destination, long maxBytes, CancellationToken cancellationToken);

    /// <summary>
    /// Un morceau d'un envoi (AZC-10) par <c>POST /api/station/{station}/files/upload</c> (protocole Flow.js). Le fichier
    /// n'est créé qu'à réception du dernier morceau. La clé doit porter le droit <i>Media</i> d'AzuraCast.
    /// </summary>
    Task<AzuraCastUploadStatus> UploadChunkAsync(Uri endpoint, string station, string apiKey, AzuraCastUploadChunk chunk,
        CancellationToken cancellationToken);

    /// <summary>Titre, artiste, album et genre d'un titre (<c>PUT /api/station/{station}/file/{id}</c>) ; un champ nul reste.</summary>
    Task<AzuraCastFetchStatus> UpdateMediaTagsAsync(Uri endpoint, string station, string apiKey, long remoteId,
        AzuraCastTags tags, CancellationToken cancellationToken);
}

/// <summary>Envoi du titre du direct à Icecast (<c>/admin/metadata</c>, AZC-04). Mêmes conventions que <see cref="IAzuraCastClient"/>.</summary>
public interface IIcecastMetadataClient
{
    Task<AzuraCastFetchStatus> UpdateAsync(Uri endpoint, string mount, string user, string password, LiveMetadata metadata,
        CancellationToken cancellationToken);
}

/// <summary>Simulateur en mémoire pour les tests : réponse fixe, panne choisie ou réponse qui ne vient jamais.</summary>
internal sealed class AzuraCastSimulator : IAzuraCastClient, IIcecastMetadataClient
{
    private AzuraCastNowPlaying nowPlaying = Sample(false);
    private IReadOnlyList<AzuraCastScheduleEntry> schedule = [];
    private int failure;
    private int scheduleFailure;
    private int metadataFailure;
    private int hang;
    private int metadataHang;
    private int requests;
    private int scheduleRequests;
    private string? lastApiKey;
    private readonly Lock gate = new();
    private readonly List<(string Target, LiveMetadata Metadata, string Secret)> sent = [];

    public AzuraCastNowPlaying NowPlaying { get => Volatile.Read(ref nowPlaying); set => Volatile.Write(ref nowPlaying, value); }
    public IReadOnlyList<AzuraCastScheduleEntry> Schedule { get => Volatile.Read(ref schedule); set => Volatile.Write(ref schedule, value); }

    /// <summary><see cref="AzuraCastFetchStatus.Ok"/> : réponse normale ; sinon la panne renvoyée.</summary>
    public AzuraCastFetchStatus Failure
    {
        get => (AzuraCastFetchStatus)Volatile.Read(ref failure);
        set => Volatile.Write(ref failure, (int)value);
    }

    public AzuraCastFetchStatus ScheduleFailure
    {
        get => (AzuraCastFetchStatus)Volatile.Read(ref scheduleFailure);
        set => Volatile.Write(ref scheduleFailure, (int)value);
    }

    public AzuraCastFetchStatus MetadataFailure
    {
        get => (AzuraCastFetchStatus)Volatile.Read(ref metadataFailure);
        set => Volatile.Write(ref metadataFailure, (int)value);
    }

    /// <summary>Vrai : la requête attend jusqu'à son annulation (délai dépassé).</summary>
    public bool Hang { get => Volatile.Read(ref hang) != 0; set => Volatile.Write(ref hang, value ? 1 : 0); }
    public bool MetadataHang { get => Volatile.Read(ref metadataHang) != 0; set => Volatile.Write(ref metadataHang, value ? 1 : 0); }
    public int Requests => Volatile.Read(ref requests);
    public int ScheduleRequests => Volatile.Read(ref scheduleRequests);
    public string? LastApiKey => Volatile.Read(ref lastApiKey);

    /// <summary>Métadonnées reçues : « azuracast » ou « icecast », le titre et le secret présenté (clé ou mot de passe).</summary>
    public IReadOnlyList<(string Target, LiveMetadata Metadata, string Secret)> Sent
    {
        get { lock (gate) return [.. sent]; }
    }

    public bool IsLive
    {
        get => NowPlaying.IsLive;
        set => NowPlaying = NowPlaying with { IsLive = value, StreamerName = value ? "Studio" : null };
    }

    public async Task<AzuraCastFetch> GetNowPlayingAsync(Uri endpoint, string station, string? apiKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref requests);
        Volatile.Write(ref lastApiKey, apiKey);
        if (Hang)
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        var status = Failure;
        return status == AzuraCastFetchStatus.Ok ? AzuraCastFetch.Success(NowPlaying) : new AzuraCastFetch(status);
    }

    public Task<AzuraCastSchedule> GetScheduleAsync(Uri endpoint, string station, string? apiKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref scheduleRequests);
        var status = ScheduleFailure;
        return Task.FromResult(status == AzuraCastFetchStatus.Ok ? AzuraCastSchedule.Success(Schedule) : new AzuraCastSchedule(status));
    }

    public Task<AzuraCastFetchStatus> UpdateMetadataAsync(Uri endpoint, string station, string apiKey, LiveMetadata metadata,
        CancellationToken cancellationToken) => Record("azuracast", metadata, apiKey, cancellationToken);

    public Task<AzuraCastFetchStatus> UpdateAsync(Uri endpoint, string mount, string user, string password,
        LiveMetadata metadata, CancellationToken cancellationToken) => Record("icecast", metadata, password, cancellationToken);

    private async Task<AzuraCastFetchStatus> Record(string target, LiveMetadata metadata, string secret,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (MetadataHang)
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        var status = MetadataFailure;
        if (status == AzuraCastFetchStatus.Ok)
            lock (gate)
                sent.Add((target, metadata, secret));
        return status;
    }

    private IReadOnlyList<AzuraCastMediaItem> media = [];
    private int mediaFailure;
    private int mediaRequests;
    private int downloads;

    /// <summary>Médiathèque servie (AZC-03), découpée en pages de <see cref="MediaPageSize"/> titres.</summary>
    public IReadOnlyList<AzuraCastMediaItem> Media { get => Volatile.Read(ref media); set => Volatile.Write(ref media, value); }
    public int MediaPageSize { get; set; } = 500;
    public AzuraCastFetchStatus MediaFailure
    {
        get => (AzuraCastFetchStatus)Volatile.Read(ref mediaFailure);
        set => Volatile.Write(ref mediaFailure, (int)value);
    }
    public int MediaRequests => Volatile.Read(ref mediaRequests);
    public int Downloads => Volatile.Read(ref downloads);

    /// <summary>Contenu servi pour un téléchargement : quelques octets fixes par défaut.</summary>
    public Func<AzuraCastMediaItem, byte[]> FileContent { get; set; } = item => System.Text.Encoding.UTF8.GetBytes(item.UniqueId);

    public Task<AzuraCastMediaPage> GetMediaPageAsync(Uri endpoint, string station, string? apiKey, int page,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref mediaRequests);
        Volatile.Write(ref lastApiKey, apiKey);
        var status = MediaFailure;
        if (status != AzuraCastFetchStatus.Ok)
            return Task.FromResult(new AzuraCastMediaPage(status));
        var all = Media;
        int size = Math.Max(1, MediaPageSize);
        int pages = Math.Max(1, (all.Count + size - 1) / size);
        return Task.FromResult(AzuraCastMediaPage.Success([.. all.Skip((page - 1) * size).Take(size)], pages));
    }

    public async Task<AzuraCastFetchStatus> DownloadMediaAsync(Uri endpoint, string station, string? apiKey, long remoteId,
        Stream destination, long maxBytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref downloads);
        if (Hang)
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
        var status = MediaFailure;
        if (status != AzuraCastFetchStatus.Ok)
            return status;
        if (Media.FirstOrDefault(item => item.RemoteId == remoteId) is not { } found)
            return AzuraCastFetchStatus.NotFound;
        var bytes = FileContent(found);
        if (bytes.Length > maxBytes)
            return AzuraCastFetchStatus.InvalidResponse;
        await destination.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        return AzuraCastFetchStatus.Ok;
    }

    private readonly MemoryStream uploading = new();
    private readonly List<(string Path, byte[] Content)> uploads = [];
    private readonly List<(long RemoteId, AzuraCastTags Tags)> tagged = [];

    /// <summary>Envois complets (AZC-10) et tags reçus.</summary>
    public IReadOnlyList<(string Path, byte[] Content)> Uploads { get { lock (gate) return [.. uploads]; } }
    public IReadOnlyList<(long RemoteId, AzuraCastTags Tags)> Tagged { get { lock (gate) return [.. tagged]; } }
    public AzuraCastUploadStatus UploadFailure { get; set; }
    public AzuraCastFetchStatus TagsFailure { get; set; }

    /// <summary>Durée annoncée par AzuraCast pour un fichier reçu ; nulle par défaut (inconnue).</summary>
    public Func<byte[], TimeSpan?> UploadedLength { get; set; } = _ => null;

    public Task<AzuraCastUploadStatus> UploadChunkAsync(Uri endpoint, string station, string apiKey,
        AzuraCastUploadChunk chunk, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref lastApiKey, apiKey);
        if (UploadFailure != AzuraCastUploadStatus.Ok)
            return Task.FromResult(UploadFailure);
        lock (gate)
        {
            if (chunk.Number == 1)
                uploading.SetLength(0);
            uploading.Write(chunk.Data.Span);
            if (chunk.Number == chunk.Total)
            {
                var content = uploading.ToArray();
                string path = chunk.Directory.Length == 0 ? chunk.FileName : chunk.Directory + "/" + chunk.FileName;
                uploads.Add((path, content));
                long id = Media.Count == 0 ? 1 : Media.Max(item => item.RemoteId) + 1;
                Media = [.. Media, new AzuraCastMediaItem(id, "up" + id, path, chunk.FileName, null, null, null,
                    UploadedLength(content), default)];
            }
        }
        return Task.FromResult(AzuraCastUploadStatus.Ok);
    }

    public Task<AzuraCastFetchStatus> UpdateMediaTagsAsync(Uri endpoint, string station, string apiKey, long remoteId,
        AzuraCastTags tags, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TagsFailure != AzuraCastFetchStatus.Ok)
            return Task.FromResult(TagsFailure);
        lock (gate)
        {
            tagged.Add((remoteId, tags));
            Media = [.. Media.Select(item => item.RemoteId != remoteId ? item : item with
            {
                Title = tags.Title, Artist = tags.Artist ?? item.Artist, Album = tags.Album ?? item.Album,
                Genre = tags.Genre ?? item.Genre
            })];
        }
        return Task.FromResult(AzuraCastFetchStatus.Ok);
    }

    internal static AzuraCastNowPlaying Sample(bool live) =>
        new(true, "Radio test", 12, new AzuraCastSong("Titre H24", "Artiste H24"), DateTimeOffset.UnixEpoch,
            TimeSpan.FromMinutes(3), new AzuraCastSong("Titre suivant", "Artiste suivant"), live, live ? "Studio" : null, null);
}

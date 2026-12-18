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
/// Lecture du Now Playing AzuraCast. Une annulation (arrêt ou délai dépassé) remonte en
/// <see cref="OperationCanceledException"/> ; toute autre panne est rendue comme un statut, jamais comme une exception.
/// La clé API, facultative, ne figure dans aucun message ni journal.
/// </summary>
public interface IAzuraCastClient
{
    Task<AzuraCastFetch> GetNowPlayingAsync(Uri endpoint, string station, string? apiKey, CancellationToken cancellationToken);
}

/// <summary>Simulateur en mémoire pour les tests : réponse fixe, panne choisie ou réponse qui ne vient jamais.</summary>
internal sealed class AzuraCastSimulator : IAzuraCastClient
{
    private AzuraCastNowPlaying nowPlaying = Sample(false);
    private int failure;
    private int hang;
    private int requests;
    private string? lastApiKey;

    public AzuraCastNowPlaying NowPlaying { get => Volatile.Read(ref nowPlaying); set => Volatile.Write(ref nowPlaying, value); }

    /// <summary><see cref="AzuraCastFetchStatus.Ok"/> : réponse normale ; sinon la panne renvoyée.</summary>
    public AzuraCastFetchStatus Failure
    {
        get => (AzuraCastFetchStatus)Volatile.Read(ref failure);
        set => Volatile.Write(ref failure, (int)value);
    }

    /// <summary>Vrai : la requête attend jusqu'à son annulation (délai dépassé).</summary>
    public bool Hang { get => Volatile.Read(ref hang) != 0; set => Volatile.Write(ref hang, value ? 1 : 0); }
    public int Requests => Volatile.Read(ref requests);
    public string? LastApiKey => Volatile.Read(ref lastApiKey);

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

    internal static AzuraCastNowPlaying Sample(bool live) =>
        new(true, "Radio test", 12, new AzuraCastSong("Titre H24", "Artiste H24"), DateTimeOffset.UnixEpoch,
            TimeSpan.FromMinutes(3), new AzuraCastSong("Titre suivant", "Artiste suivant"), live, live ? "Studio" : null, null);
}

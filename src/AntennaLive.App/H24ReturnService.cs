using AntennaLive.Audio;
using AntennaLive.Integrations.X32;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AntennaLive.App;

/// <summary>
/// Off : personne n'écoute. Connecting : première connexion, avant tout son décodé. Receiving : son décodé reçu.
/// Lost : plus de son après le début de la réception. Failed : la première connexion n'a pas abouti.
/// </summary>
public enum H24ReturnStatus { Off, Connecting, Receiving, Lost, Failed }

/// <summary><see cref="Fader"/> : null si aucune tranche réglée ou position inconnue.</summary>
public sealed record H24ReturnSnapshot(H24ReturnStatus Status, bool IsConfigured, bool Pfl, bool CanPfl, int? Channel,
    bool? Fader)
{
    public static H24ReturnSnapshot Off { get; } = new(H24ReturnStatus.Off, false, false, false, null, null);
}

/// <summary>
/// Écoute du retour antenne H24 (AZC-12, ADR-48). Le fader de la tranche d'écoute levé ou le PFL H24 actif ouvrent le flux ;
/// sans aucune des deux demandes, il est fermé. Le réseau et le décodage restent hors du moteur : une panne du flux ne
/// change que le voyant. Une perte relance la connexion toutes les <see cref="RetryDelay"/> tant que l'écoute est demandée.
/// </summary>
public sealed class H24ReturnService : IHostedService, IDisposable
{
    public static readonly TimeSpan LossDelay = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    // Media Foundation met plusieurs secondes en tampon avant le premier son : 8,7 s mesurées pour un flux parti avec 4 s de retard.
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Period = TimeSpan.FromMilliseconds(250);

    private readonly H24ReturnPreferences preferences;
    private readonly X32Channels channels;
    private readonly X32Preferences x32;
    private readonly IX32Console console;
    private readonly StudioPlayers players;
    private readonly StudioOutput output;
    private readonly StreamDecoderFactory open;
    private readonly TimeProvider time;
    private readonly ILogger<H24ReturnService> logger;
    private readonly Lock gate = new();
    private ITimer? timer;
    private H24Stream? stream;
    private long retryAt;
    private bool pfl;
    private H24ReturnStatus status;
    private H24ReturnSnapshot snapshot = H24ReturnSnapshot.Off;

    public H24ReturnService(H24ReturnPreferences preferences, X32Channels channels, X32Preferences x32, IX32Console console,
        StudioPlayers players, StudioOutput output, StreamDecoderFactory open, TimeProvider time,
        ILogger<H24ReturnService> logger)
    {
        this.preferences = preferences;
        this.channels = channels;
        this.x32 = x32;
        this.console = console;
        this.players = players;
        this.output = output;
        this.open = open;
        this.time = time;
        this.logger = logger;
    }

    public H24ReturnSnapshot Snapshot => Volatile.Read(ref snapshot);

    /// <summary>Levé hors du thread UI quand l'instantané change.</summary>
    public event Action? Changed;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        channels.Changed += Evaluate;
        preferences.Changed += Evaluate;
        timer = time.CreateTimer(_ => Evaluate(), null, Period, Period);
        Evaluate();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        channels.Changed -= Evaluate;
        preferences.Changed -= Evaluate;
        timer?.Dispose();
        timer = null;
        lock (gate)
        {
            pfl = false;
            Close();
            status = H24ReturnStatus.Off;
        }
        return Task.CompletedTask;
    }

    /// <summary>Bouton PFL H24. Refusé (faux) sans flux réglé ou sans sortie de pré-écoute.</summary>
    public bool SetPfl(bool on)
    {
        lock (gate)
            pfl = on;
        Evaluate();
        return Snapshot.Pfl == on;
    }

    /// <summary>Relit la console, la sortie et le flux : appelé par l'horloge, la console et les réglages.</summary>
    internal void Evaluate()
    {
        H24ReturnSnapshot next;
        lock (gate)
            next = EvaluateLocked();
        if (Interlocked.Exchange(ref snapshot, next) != next)
            Changed?.Invoke();
    }

    private H24ReturnSnapshot EvaluateLocked()
    {
        var settings = preferences.Current;
        bool canPfl = settings.IsConfigured && output.CanPflH24;
        if (pfl && !canPfl)
        {
            pfl = false; // Sortie d'écoute indisponible : le retour se coupe.
            logger.LogInformation("Retour H24 : pré-écoute indisponible, PFL H24 coupé");
        }
        if (pfl && !H24Return.IsIdle(players[PlayerId.Preview].Snapshot.State))
        {
            pfl = false; // Un PFL de titre coupe le retour.
            logger.LogInformation("Retour H24 : PFL d'un titre, PFL H24 coupé");
        }

        bool? fader = FaderOf(settings);
        int pair = settings.IsConfigured && fader == true && output.HasConsolePairs &&
            H24Return.IsFreePair(players.Routing, settings.Pair) ? settings.Pair : 0;

        if (pair == 0 && !pfl)
        {
            if (status != H24ReturnStatus.Off)
                logger.LogInformation("Retour H24 arrêté");
            Close();
            status = H24ReturnStatus.Off;
        }
        else
            Follow(settings.Stream!, pair);
        return new(status, settings.IsConfigured, pfl, canPfl, settings.Channel, fader);
    }

    private bool? FaderOf(H24ReturnSettings settings)
    {
        if (settings.Channel is not { } channel || console.State.Status != X32Status.Connected ||
            x32.Channels.PlayerOf(channel) is not null || x32.Microphones.Contains(channel))
            return null;
        return channels.IsRaised(channel);
    }

    private void Follow(Uri source, int pair)
    {
        long now = time.GetTimestamp();
        if (stream is not null && stream.Source != source)
        {
            Close(); // Autre flux réglé : nouvelle connexion, comme au départ.
            status = H24ReturnStatus.Off;
        }

        if (stream is null)
        {
            if (status == H24ReturnStatus.Off)
            {
                status = H24ReturnStatus.Connecting;
                logger.LogInformation("Retour H24 : connexion à {Host}", source.Host);
                Connect(source);
            }
            else if (now >= retryAt)
                Connect(source);
        }
        else if (stream.LastAudio is { } last)
        {
            if (status != H24ReturnStatus.Receiving)
                logger.LogInformation("Retour H24 : réception du flux");
            status = H24ReturnStatus.Receiving;
            if (stream.Ended || time.GetElapsedTime(last, now) >= LossDelay)
            {
                logger.LogWarning("Retour H24 : flux perdu pendant l'écoute");
                status = H24ReturnStatus.Lost;
                Retry(now);
            }
        }
        else if (stream.Ended || time.GetElapsedTime(stream.StartedAt, now) >= ConnectTimeout)
        {
            if (status == H24ReturnStatus.Connecting)
            {
                logger.LogWarning("Retour H24 : échec de connexion");
                status = H24ReturnStatus.Failed;
            }
            Retry(now);
        }

        players.H24Return.Route = stream is null ? null : new H24Route(stream, pair, pfl);
    }

    private void Connect(Uri source)
    {
        stream = new H24Stream(source, open, time);
        stream.Start();
    }

    private void Retry(long now)
    {
        Close();
        retryAt = now + (long)(RetryDelay.TotalSeconds * time.TimestampFrequency);
    }

    private void Close()
    {
        players.H24Return.Route = null;
        stream?.Dispose();
        stream = null;
    }

    public void Dispose()
    {
        timer?.Dispose();
        lock (gate)
            Close();
    }
}

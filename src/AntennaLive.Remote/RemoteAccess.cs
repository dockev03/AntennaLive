using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.Remote;

public enum PairingStatus { Paired, Wrong, Locked }

public sealed record PairingResult(PairingStatus Status, string? Token = null, DateTimeOffset? Expires = null);

public sealed record PairingCode(string Code, DateTimeOffset Expires);

/// <summary>
/// Tablettes autorisées (ADR-76) : code à usage unique affiché au studio, puis jeton aléatoire de 256 bits dont seul le hash
/// est gardé. Les accès sont lus en mémoire à chaque requête, donc une révocation compte dès la requête suivante.
/// </summary>
public sealed class RemoteAccess(RemoteDeviceRepository repository, TimeProvider time) : IDisposable
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan PresenterLifetime = TimeSpan.FromHours(12);
    public const int MaxCommandsPerSecond = 5;

    private sealed record Pending(string Code, string Name, long PageId, bool Permanent, long CreatedAt);

    private readonly Lock gate = new();
    private readonly SemaphoreSlim storage = new(1, 1);
    private readonly Dictionary<long, Queue<long>> commands = [];
    private AccessLockout lockout = new(time);
    private Dictionary<string, RemoteDevice> devices = [];
    private Pending? pending;

    public IReadOnlyList<RemoteDevice> Devices
    {
        get
        {
            lock (gate)
                return [.. devices.Values.Where(IsCurrent).OrderBy(d => d.Id)];
        }
    }

    /// <summary>Vrai tant que le code affiché au studio peut encore servir.</summary>
    public bool HasPendingCode
    {
        get
        {
            lock (gate)
                return CurrentCode() is not null;
        }
    }

    /// <summary>Relit la base : une page supprimée a emporté ses accès (déclencheur de la migration 031).</summary>
    public async Task ReloadAsync(CancellationToken token)
    {
        await storage.WaitAsync(token).ConfigureAwait(false);
        try { await ReadAsync(token).ConfigureAwait(false); }
        finally { storage.Release(); }
    }

    /// <summary>Nouveau code ; le précédent ne vaut plus rien.</summary>
    /// <param name="permanent">Sans échéance : l'appelant a vérifié le droit Admin.</param>
    public PairingCode CreateCode(string name, long pageId, bool permanent)
    {
        name = name.Trim();
        if (name.Length is 0 or > RemoteDeviceRepository.MaxNameLength)
            throw new ArgumentOutOfRangeException(nameof(name));
        string code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        lock (gate)
        {
            pending = new Pending(code, name, pageId, permanent, time.GetTimestamp());
            lockout = new AccessLockout(time);
        }
        return new PairingCode(code, time.GetUtcNow() + CodeLifetime);
    }

    public void CancelCode()
    {
        lock (gate)
            pending = null;
    }

    public async Task<PairingResult> PairAsync(string? code, CancellationToken token)
    {
        Pending accepted;
        lock (gate)
        {
            // Sans code en attente, rien à deviner : aucun échec n'est compté, personne ne peut bloquer le studio.
            if (CurrentCode() is not { } waiting)
                return new PairingResult(PairingStatus.Wrong);
            if (lockout.IsLocked)
                return new PairingResult(PairingStatus.Locked);
            if (!AccessCode.IsValid(code) ||
                !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(code!), Encoding.ASCII.GetBytes(waiting.Code)))
            {
                lockout.RegisterFailure();
                return new PairingResult(PairingStatus.Wrong);
            }
            accepted = waiting;
            pending = null; // Usage unique, même si deux tablettes envoient le code en même temps.
        }

        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow();
        DateTimeOffset? expires = accepted.Permanent ? null : now + PresenterLifetime;
        await storage.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!await repository.AddAsync(accepted.Name, Hash(secret), accepted.PageId, now, expires, token).ConfigureAwait(false))
                return new PairingResult(PairingStatus.Wrong);
            await ReadAsync(token).ConfigureAwait(false);
        }
        finally { storage.Release(); }
        return new PairingResult(PairingStatus.Paired, secret, expires);
    }

    public bool TryAuthenticate(string? secret, [NotNullWhen(true)] out RemoteDevice? device)
    {
        device = null;
        if (secret is not { Length: 64 })
            return false;
        string hash = Hash(secret);
        lock (gate)
            return devices.TryGetValue(hash, out device) && IsCurrent(device);
    }

    /// <summary>Faux au-delà de <see cref="MaxCommandsPerSecond"/> commandes sur la dernière seconde.</summary>
    public bool TryTakeCommand(long deviceId)
    {
        lock (gate)
        {
            if (!commands.TryGetValue(deviceId, out var recent))
                commands[deviceId] = recent = new Queue<long>();
            while (recent.TryPeek(out long oldest) && time.GetElapsedTime(oldest) >= TimeSpan.FromSeconds(1))
                recent.Dequeue();
            if (recent.Count >= MaxCommandsPerSecond)
                return false;
            recent.Enqueue(time.GetTimestamp());
            return true;
        }
    }

    public async Task RevokeAsync(long id, CancellationToken token)
    {
        // La mémoire d'abord : l'accès tombe tout de suite, même si la base tarde.
        lock (gate)
            devices = devices.Where(d => d.Value.Id != id).ToDictionary();
        await storage.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await repository.RemoveAsync(id, token).ConfigureAwait(false);
            await ReadAsync(token).ConfigureAwait(false);
        }
        finally { storage.Release(); }
    }

    public void Dispose() => storage.Dispose();

    private async Task ReadAsync(CancellationToken token)
    {
        var stored = await repository.ListAsync(time.GetUtcNow(), token).ConfigureAwait(false);
        lock (gate)
        {
            devices = stored.ToDictionary(d => d.TokenHash);
            foreach (long gone in commands.Keys.Except(stored.Select(d => d.Id)).ToArray())
                commands.Remove(gone);
        }
    }

    private Pending? CurrentCode() =>
        pending is { } code && time.GetElapsedTime(code.CreatedAt) < CodeLifetime ? code : null;

    private bool IsCurrent(RemoteDevice device) => device.ExpiresUtc is not { } expires || expires > time.GetUtcNow();

    // Un jeton de 256 bits aléatoires ne se devine pas : un hash simple suffit, sans PBKDF2 à chaque requête.
    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(secret)));
}

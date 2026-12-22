using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Remote;

namespace AntennaLive.App;

/// <summary>Réglage de la télécommande. Le certificat contient sa clé privée : chiffré DPAPI, jamais en clair (règle 3).</summary>
internal sealed record RemoteSettings(bool Enabled = false, int Port = RemoteSettings.DefaultPort, byte[]? ProtectedCertificate = null)
{
    public const int DefaultPort = 8443, MinPort = 1024, MaxPort = 65535;

    public bool IsValid => Port is >= MinPort and <= MaxPort && ProtectedCertificate is not { Length: 0 };
}

/// <summary>Réglage local <c>remote.v1</c> (ANI-10, ADR-76). Illisible : télécommande coupée.</summary>
internal sealed class RemotePreferences(SettingRepository repository, SecretProtector protector)
{
    internal const string Key = "remote.v1";
    private readonly SemaphoreSlim saving = new(1, 1);
    private readonly SemaphoreSlim creating = new(1, 1);
    private RemoteSettings current = new();
    private volatile bool loadFailed;

    public RemoteSettings Current => Volatile.Read(ref current);
    public bool LoadFailed => loadFailed;
    public event Action? Changed;

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var json = await repository.GetAsync(Key, token).ConfigureAwait(false);
            if (json is null)
                return;
            if (JsonSerializer.Deserialize<RemoteSettings>(json) is { IsValid: true } stored)
                Volatile.Write(ref current, stored);
            else
                loadFailed = true;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            loadFailed = true;
        }
    }

    /// <summary>Faux si le port est hors limites.</summary>
    public async Task<bool> SaveAsync(bool enabled, int port, CancellationToken token)
    {
        if (port is < RemoteSettings.MinPort or > RemoteSettings.MaxPort)
            return false;
        await StoreAsync(settings => settings with { Enabled = enabled, Port = port }, token).ConfigureAwait(false);
        loadFailed = false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Certificat enregistré, ou un nouveau s'il manque, expire bientôt ou ne se déchiffre plus (base copiée d'un autre
    /// poste). Il ne change pas avec l'adresse IP : les tablettes n'ont pas à l'accepter de nouveau.
    /// </summary>
    public async Task<X509Certificate2> GetCertificateAsync(DateTimeOffset now, CancellationToken token)
    {
        // La télécommande et la supervision (ADR-83) partagent ce certificat : elles ne doivent pas en créer deux.
        await creating.WaitAsync(token).ConfigureAwait(false);
        try { return await ReadOrCreateCertificateAsync(now, token).ConfigureAwait(false); }
        finally { creating.Release(); }
    }

    private async Task<X509Certificate2> ReadOrCreateCertificateAsync(DateTimeOffset now, CancellationToken token)
    {
        if (Current.ProtectedCertificate is { } cipher)
        {
            try
            {
                var plain = protector.Unprotect(cipher, DataProtectionScope.LocalMachine);
                try
                {
                    var stored = RemoteCertificate.Load(plain);
                    if (!RemoteCertificate.NeedsRenewal(stored, now))
                        return stored;
                    stored.Dispose();
                }
                finally { CryptographicOperations.ZeroMemory(plain); }
            }
            catch (CryptographicException) { }
        }

        var created = RemoteCertificate.Create(Dns.GetHostName(), RemoteNetwork.LocalAddresses(), now);
        try
        {
            var protectedCertificate = protector.Protect(created, DataProtectionScope.LocalMachine);
            await StoreAsync(settings => settings with { ProtectedCertificate = protectedCertificate }, token).ConfigureAwait(false);
            return RemoteCertificate.Load(created);
        }
        finally { CryptographicOperations.ZeroMemory(created); }
    }

    // L'écran et le service écrivent le même réglage : l'un ne doit pas effacer ce que l'autre vient d'enregistrer.
    private async Task StoreAsync(Func<RemoteSettings, RemoteSettings> change, CancellationToken token)
    {
        await saving.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var updated = change(Current);
            await repository.SetAsync(Key, JsonSerializer.Serialize(updated), token).ConfigureAwait(false);
            Volatile.Write(ref current, updated);
        }
        finally { saving.Release(); }
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Integrations.Portal;

namespace AntennaLive.App;

internal sealed record PortalSettings(Uri? Address = null, byte[]? ProtectedToken = null, string DeviceName = "")
{
    public bool IsPaired => Address is not null && ProtectedToken is not null;

    public bool IsValid =>
        (Address is null || PortalAddress.IsValid(Address)) &&
        (ProtectedToken is null || Address is not null && ProtectedToken.Length > 0) && DeviceName is not null;
}

/// <summary>Association au portail. Le jeton, montré une seule fois par le portail, est chiffré DPAPI comme les autres.</summary>
internal sealed class PortalPreferences(SettingRepository repository, SecretProtector protector)
{
    internal const string Key = "portal.v1";
    private PortalSettings current = new();
    private volatile bool loadFailed;
    public PortalSettings Current => Volatile.Read(ref current);
    public bool LoadFailed => loadFailed;

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            if (await repository.GetAsync(Key, token).ConfigureAwait(false) is not { } json)
                return;
            var stored = JsonSerializer.Deserialize<PortalSettings>(json);
            if (stored is not { IsValid: true })
            {
                loadFailed = true;
                return;
            }
            if (stored.ProtectedToken is { } cipher)
                CryptographicOperations.ZeroMemory(protector.Unprotect(cipher, DataProtectionScope.LocalMachine));
            Volatile.Write(ref current, stored);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            loadFailed = true;
        }
    }

    public Task SaveAsync(Uri address, string secret, string deviceName, CancellationToken token)
    {
        var plain = Encoding.UTF8.GetBytes(secret);
        try
        {
            return WriteAsync(new(address, protector.Protect(plain, DataProtectionScope.LocalMachine), deviceName), token);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    /// <summary>Dissociation : le jeton est oublié, l'adresse reste proposée.</summary>
    public Task ForgetAsync(CancellationToken token) => WriteAsync(new(Current.Address), token);

    /// <summary>Jeton en clair, pour les requêtes de l'association en cours.</summary>
    public string ReadToken(PortalSettings settings)
    {
        var plain = protector.Unprotect(settings.ProtectedToken!, DataProtectionScope.LocalMachine);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private async Task WriteAsync(PortalSettings settings, CancellationToken token)
    {
        await repository.SetAsync(Key, JsonSerializer.Serialize(settings), token).ConfigureAwait(false);
        Volatile.Write(ref current, settings);
        loadFailed = false;
    }
}

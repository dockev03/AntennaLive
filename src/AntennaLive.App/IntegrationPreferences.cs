using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.App;

internal sealed record IntegrationSettings(bool AzuraCastEnabled = false, bool OnAirDeskEnabled = false,
    Uri? Endpoint = null, byte[]? ProtectedToken = null);

internal sealed class IntegrationPreferences(SettingRepository repository, SecretProtector protector)
{
    internal const string Key = "integrations.v1";
    private IntegrationSettings current = new();
    private volatile bool loadFailed;
    public IntegrationSettings Current => Volatile.Read(ref current);
    public bool LoadFailed => loadFailed;
    public event Action? Changed;

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var json = await repository.GetAsync(Key, token).ConfigureAwait(false);
            if (json is null)
                return;
            var stored = JsonSerializer.Deserialize<IntegrationSettings>(json);
            if (stored is null || !IsValid(stored))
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

    public async Task<bool> SaveAsync(bool azuraCastEnabled, bool onAirDeskEnabled, string address,
        string password, CancellationToken token)
    {
        Uri? endpoint = null;
        if (!string.IsNullOrWhiteSpace(address) &&
            (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out endpoint) || !OnAirDeskNetwork.IsEndpoint(endpoint)))
            return false;
        if (password.Any(char.IsWhiteSpace) || password.Any(char.IsControl))
            return false;

        var old = Current;
        var cipher = endpoint == old.Endpoint ? old.ProtectedToken : null;
        if (password.Length > 0)
        {
            var plain = Encoding.UTF8.GetBytes(password);
            try { cipher = protector.Protect(plain, DataProtectionScope.LocalMachine); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        var updated = new IntegrationSettings(azuraCastEnabled, onAirDeskEnabled, endpoint, cipher);
        if (!IsValid(updated))
            return false;

        await repository.SetAsync(Key, JsonSerializer.Serialize(updated), token).ConfigureAwait(false);
        Volatile.Write(ref current, updated);
        loadFailed = false;
        Changed?.Invoke();
        return true;
    }

    public string ReadToken(IntegrationSettings settings)
    {
        var plain = protector.Unprotect(settings.ProtectedToken!, DataProtectionScope.LocalMachine);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static bool IsValid(IntegrationSettings settings) =>
        (settings.Endpoint is null || OnAirDeskNetwork.IsEndpoint(settings.Endpoint)) &&
        (settings.ProtectedToken is null || settings.Endpoint is not null && settings.ProtectedToken.Length > 0) &&
        (!settings.OnAirDeskEnabled || settings.ProtectedToken is not null);
}

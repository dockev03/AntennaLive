using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Remote;

namespace AntennaLive.App;

/// <summary>Réglage de la supervision. Le jeton n'est pas conservé : seule son empreinte l'est.</summary>
internal sealed record HealthSettings(bool Enabled = false, int Port = HealthSettings.DefaultPort, string? TokenHash = null)
{
    public const int DefaultPort = 8444;

    public bool IsValid => Port is >= RemoteSettings.MinPort and <= RemoteSettings.MaxPort && (!Enabled || TokenHash is { Length: > 0 });
}

/// <summary>Réglage local <c>health.v1</c> (INS-14, ADR-83). Illisible : supervision coupée.</summary>
internal sealed class HealthPreferences(SettingRepository repository)
{
    internal const string Key = "health.v1";
    private readonly SemaphoreSlim saving = new(1, 1);
    private HealthSettings current = new();
    private volatile bool loadFailed;

    public HealthSettings Current => Volatile.Read(ref current);
    public bool LoadFailed => loadFailed;
    public event Action? Changed;

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var json = await repository.GetAsync(Key, token).ConfigureAwait(false);
            if (json is null)
                return;
            if (JsonSerializer.Deserialize<HealthSettings>(json) is { IsValid: true } stored)
                Volatile.Write(ref current, stored);
            else
                loadFailed = true;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            loadFailed = true;
        }
    }

    /// <summary>
    /// Enregistre l'activation et le port. Le jeton renvoyé n'est non nul que s'il vient d'être créé : activation sans
    /// jeton, ou renouvellement demandé. C'est la seule occasion de le lire.
    /// </summary>
    public async Task<string?> SaveAsync(bool enabled, int port, bool newToken, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, RemoteSettings.MinPort);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, RemoteSettings.MaxPort);
        string? created = null;
        await saving.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var updated = Current with { Enabled = enabled, Port = port };
            if (newToken || enabled && updated.TokenHash is null)
            {
                (created, string hash) = HealthToken.Create();
                updated = updated with { TokenHash = hash };
            }
            await repository.SetAsync(Key, JsonSerializer.Serialize(updated), token).ConfigureAwait(false);
            Volatile.Write(ref current, updated);
            loadFailed = false;
        }
        finally { saving.Release(); }
        Changed?.Invoke();
        return created;
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AntennaLive.Data;
using AntennaLive.Integrations.Webhooks;

namespace AntennaLive.App;

/// <summary>Valeur d'en-tête stockée : le nom reste lisible, la valeur est chiffrée par DPAPI (jamais de secret en clair).</summary>
internal sealed record StoredHeader(string Name, byte[] ProtectedValue);

internal sealed record StoredWebhook(Guid Id, string Name, bool Enabled, WebhookEvent Event, string Method, string Url,
    string Body, List<StoredHeader> Headers);

/// <summary>Saisie de l'écran : <c>NewValue</c> vide conserve la valeur déjà enregistrée sous ce nom d'en-tête.</summary>
internal sealed record HeaderEdit(string Name, string NewValue);

internal sealed record WebhookEdit(Guid Id, string Name, bool Enabled, WebhookEvent Event, string Method, string Url,
    string Body, IReadOnlyList<HeaderEdit> Headers);

internal sealed class WebhookPreferences(SettingRepository repository, SecretProtector protector)
{
    internal const string Key = "webhooks.v1";
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    private IReadOnlyList<StoredWebhook> current = [];
    private volatile bool loadFailed;

    public IReadOnlyList<StoredWebhook> Current => Volatile.Read(ref current);
    public bool LoadFailed => loadFailed;
    public event Action? Changed;

    public async Task LoadAsync(CancellationToken token)
    {
        try
        {
            var json = await repository.GetAsync(Key, token).ConfigureAwait(false);
            if (json is null)
                return;
            var stored = JsonSerializer.Deserialize<List<StoredWebhook>>(json, Json);
            if (stored is null || !IsValid(stored))
            {
                loadFailed = true;
                return;
            }
            Volatile.Write(ref current, stored);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            loadFailed = true;
        }
    }

    public async Task<bool> SaveAsync(IReadOnlyList<WebhookEdit> edits, CancellationToken token)
    {
        var old = Current.ToDictionary(w => w.Id);
        var updated = new List<StoredWebhook>();
        foreach (var edit in edits)
        {
            if (!Uri.TryCreate(edit.Url.Trim(), UriKind.Absolute, out _))
                return false;
            old.TryGetValue(edit.Id, out var before);
            var headers = new List<StoredHeader>();
            foreach (var header in edit.Headers)
            {
                string name = header.Name.Trim();
                if (header.NewValue.Length > 0)
                {
                    if (!WebhookRules.IsValidHeader(new WebhookHeader(name, header.NewValue)))
                        return false;
                    headers.Add(new StoredHeader(name, Protect(header.NewValue)));
                }
                else if (before?.Headers.FirstOrDefault(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } kept)
                    headers.Add(kept with { Name = name });
                else
                    return false;
            }
            updated.Add(new StoredWebhook(edit.Id, edit.Name.Trim(), edit.Enabled, edit.Event, edit.Method, edit.Url.Trim(),
                edit.Body, headers));
        }
        if (!IsValid(updated))
            return false;

        await repository.SetAsync(Key, JsonSerializer.Serialize(updated, Json), token).ConfigureAwait(false);
        Volatile.Write(ref current, updated);
        loadFailed = false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Règles prêtes à l'envoi, valeurs d'en-têtes déchiffrées au moment de l'appel seulement.</summary>
    public IReadOnlyList<WebhookRule> Resolve() => Current.Select(Resolve).ToList();

    public WebhookRule Resolve(StoredWebhook stored) =>
        new(stored.Id, stored.Name, stored.Enabled, stored.Event, stored.Method, new Uri(stored.Url), stored.Body,
            stored.Headers.Select(h => new WebhookHeader(h.Name, Reveal(h.ProtectedValue))).ToList());

    private bool IsValid(List<StoredWebhook> stored)
    {
        try
        {
            return WebhookRules.IsValid(stored.Select(w =>
                new WebhookRule(w.Id, w.Name, w.Enabled, w.Event, w.Method,
                    Uri.TryCreate(w.Url, UriKind.Absolute, out var url) ? url : new Uri("file:///invalid"), w.Body,
                    w.Headers.Select(h => new WebhookHeader(h.Name, h.ProtectedValue.Length > 0 ? "x" : "")).ToList())).ToList());
        }
        catch (Exception)
        {
            return false;
        }
    }

    private byte[] Protect(string value)
    {
        var plain = Encoding.UTF8.GetBytes(value);
        try { return protector.Protect(plain, DataProtectionScope.LocalMachine); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private string Reveal(byte[] cipher)
    {
        var plain = protector.Unprotect(cipher, DataProtectionScope.LocalMachine);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}

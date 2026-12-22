using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AntennaLive.Data;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Integrations.OnAirDesk;

namespace AntennaLive.App;

internal sealed record IntegrationSettings(bool AzuraCastEnabled = false, bool OnAirDeskEnabled = false,
    Uri? Endpoint = null, byte[]? ProtectedToken = null, AzuraCastSettings? AzuraCast = null,
    bool PublishOnAirDeskCatalog = false, bool ShareOnAirDeskNotes = false)
{
    /// <summary>Réglages AzuraCast, ceux par défaut pour un fichier antérieur à 13a.</summary>
    public AzuraCastSettings AzuraCastOrDefault => AzuraCast ?? new();
}

/// <summary>Envoi du titre du direct (AZC-04, ADR-38) : aucun, API AzuraCast ou Icecast.</summary>
internal enum LiveMetadataMode { None = 0, AzuraCast = 1, Icecast = 2 }

/// <summary>
/// Accès à l'interface d'administration Icecast pour le titre du direct (AZC-04, ADR-38). Mot de passe chiffré DPAPI
/// <c>LocalMachine</c>, lié à l'adresse, au point de montage et à l'utilisateur.
/// </summary>
internal sealed record IcecastSettings(Uri? Endpoint = null, string Mount = "", string User = "", byte[]? ProtectedPassword = null)
{
    public bool IsConfigured => Endpoint is not null && ProtectedPassword is not null;

    public bool IsValid =>
        Endpoint is null
            ? Mount.Length == 0 && User.Length == 0 && ProtectedPassword is null
            : OnAirDeskNetwork.IsEndpoint(Endpoint) && IcecastMetadataClient.IsMount(Mount) && IcecastMetadataClient.IsUser(User) &&
              ProtectedPassword is not { Length: 0 };
}

/// <summary>
/// Réglages AzuraCast (AZC-02, AZC-06, ADR-37). La clé API est facultative (Now Playing public) ; chiffrée DPAPI, elle est
/// liée à l'adresse et à la station. Les délais sont en secondes, bornés à la saisie comme au chargement.
/// </summary>
internal sealed record AzuraCastSettings(Uri? Endpoint = null, string Station = "", byte[]? ProtectedKey = null,
    int PollSeconds = AzuraCastSettings.DefaultPoll, int DegradedFailures = AzuraCastSettings.DefaultFailures,
    int DegradedSeconds = AzuraCastSettings.DefaultDegraded, int LiveAlertSeconds = AzuraCastSettings.DefaultLiveAlert,
    LiveMetadataMode Metadata = LiveMetadataMode.None, IcecastSettings? Icecast = null)
{
    public IcecastSettings IcecastOrDefault => Icecast ?? new();

    public const int DefaultPoll = 15, MinPoll = 10, MaxPoll = 60;
    public const int DefaultFailures = 3, MinFailures = 1, MaxFailures = 10;
    public const int DefaultDegraded = 45, MinDegraded = 15, MaxDegraded = 600;
    public const int DefaultLiveAlert = 20, MinLiveAlert = 5, MaxLiveAlert = 300;

    public bool IsConfigured => Endpoint is not null && Station.Length > 0;

    public bool IsValid =>
        (Endpoint is null ? Station.Length == 0 && ProtectedKey is null
            : OnAirDeskNetwork.IsEndpoint(Endpoint) && AzuraCastHttpClient.IsStation(Station)) &&
        ProtectedKey is not { Length: 0 } &&
        PollSeconds is >= MinPoll and <= MaxPoll &&
        DegradedFailures is >= MinFailures and <= MaxFailures &&
        DegradedSeconds is >= MinDegraded and <= MaxDegraded &&
        LiveAlertSeconds is >= MinLiveAlert and <= MaxLiveAlert &&
        Enum.IsDefined(Metadata) && Icecast is null or { IsValid: true };
}

/// <summary>
/// Saisie AzuraCast de la fenêtre Intégrations : clé ou mot de passe vide = garder celui enregistré pour la même adresse
/// (et la même station, ou le même point de montage et utilisateur Icecast). Adresse Icecast vide = accès Icecast effacé.
/// </summary>
internal sealed record AzuraCastInput(string Address, string Station, string Key, int PollSeconds, int DegradedFailures,
    int DegradedSeconds, int LiveAlertSeconds, LiveMetadataMode Metadata = LiveMetadataMode.None, string IcecastAddress = "",
    string IcecastMount = "", string IcecastUser = "", string IcecastPassword = "");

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
            if (stored.AzuraCast?.ProtectedKey is { } key)
                CryptographicOperations.ZeroMemory(protector.Unprotect(key, DataProtectionScope.LocalMachine));
            if (stored.AzuraCast?.Icecast?.ProtectedPassword is { } password)
                CryptographicOperations.ZeroMemory(protector.Unprotect(password, DataProtectionScope.LocalMachine));
            Volatile.Write(ref current, stored);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            loadFailed = true;
        }
    }

    /// <summary>Enregistre les activations et OnAir-Desk ; les réglages AzuraCast restent ceux en cours.</summary>
    public Task<bool> SaveAsync(bool azuraCastEnabled, bool onAirDeskEnabled, string address, string password,
        CancellationToken token) =>
        SaveAsync(azuraCastEnabled, onAirDeskEnabled, address, password, null, token);

    public async Task<bool> SaveAsync(bool azuraCastEnabled, bool onAirDeskEnabled, string address,
        string password, AzuraCastInput? azuraCast, CancellationToken token, bool? publishCatalog = null,
        bool? shareNotes = null)
    {
        Uri? endpoint = null;
        if (!string.IsNullOrWhiteSpace(address) &&
            (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out endpoint) || !OnAirDeskNetwork.IsEndpoint(endpoint)))
            return false;
        if (!IsSecretText(password))
            return false;

        var old = Current;
        var cipher = endpoint == old.Endpoint ? old.ProtectedToken : null;
        if (password.Length > 0)
            cipher = Protect(password);

        var azura = old.AzuraCast;
        if (azuraCast is not null)
        {
            azura = BuildAzuraCast(azuraCast, old.AzuraCastOrDefault);
            if (azura is null)
                return false;
        }

        var updated = new IntegrationSettings(azuraCastEnabled, onAirDeskEnabled, endpoint, cipher, azura,
            publishCatalog ?? old.PublishOnAirDeskCatalog, shareNotes ?? old.ShareOnAirDeskNotes);
        if (!IsValid(updated))
            return false;

        await repository.SetAsync(Key, JsonSerializer.Serialize(updated), token).ConfigureAwait(false);
        Volatile.Write(ref current, updated);
        loadFailed = false;
        Changed?.Invoke();
        return true;
    }

    public string ReadToken(IntegrationSettings settings) => Reveal(settings.ProtectedToken!);

    /// <summary>Clé API en clair pour une seule requête ; null si aucune n'est enregistrée.</summary>
    public string? ReadAzuraCastKey(AzuraCastSettings settings) =>
        settings.ProtectedKey is { } cipher ? Reveal(cipher) : null;

    private AzuraCastSettings? BuildAzuraCast(AzuraCastInput input, AzuraCastSettings old)
    {
        Uri? endpoint = null;
        string station = input.Station.Trim();
        if (!string.IsNullOrWhiteSpace(input.Address) &&
            (!Uri.TryCreate(input.Address.Trim(), UriKind.Absolute, out endpoint) || !OnAirDeskNetwork.IsEndpoint(endpoint)))
            return null;
        if ((endpoint is null) != (station.Length == 0) || station.Length > 0 && !AzuraCastHttpClient.IsStation(station))
            return null;
        if (!IsSecretText(input.Key) || input.Key.Length > 0 && endpoint is null)
            return null;

        var key = endpoint == old.Endpoint && station == old.Station ? old.ProtectedKey : null;
        if (input.Key.Length > 0)
            key = Protect(input.Key);
        if (!BuildIcecast(input, old.IcecastOrDefault, out var icecast))
            return null;
        var settings = new AzuraCastSettings(endpoint, station, key, input.PollSeconds, input.DegradedFailures,
            input.DegradedSeconds, input.LiveAlertSeconds, input.Metadata, icecast);
        return settings.IsValid ? settings : null;
    }

    private bool BuildIcecast(AzuraCastInput input, IcecastSettings old, out IcecastSettings? icecast)
    {
        icecast = null;
        if (!IsSecretText(input.IcecastPassword))
            return false;
        if (string.IsNullOrWhiteSpace(input.IcecastAddress))
            return input.IcecastPassword.Length == 0;
        if (!Uri.TryCreate(input.IcecastAddress.Trim(), UriKind.Absolute, out var endpoint) || !OnAirDeskNetwork.IsEndpoint(endpoint))
            return false;
        string mount = input.IcecastMount.Trim(), user = input.IcecastUser.Trim();
        if (!IcecastMetadataClient.IsMount(mount) || !IcecastMetadataClient.IsUser(user))
            return false;

        var password = endpoint == old.Endpoint && mount == old.Mount && user == old.User ? old.ProtectedPassword : null;
        if (input.IcecastPassword.Length > 0)
            password = Protect(input.IcecastPassword);
        icecast = new IcecastSettings(endpoint, mount, user, password);
        return true;
    }

    /// <summary>Mot de passe Icecast en clair pour une seule requête ; null si aucun n'est enregistré.</summary>
    public string? ReadIcecastPassword(IcecastSettings settings) =>
        settings.ProtectedPassword is { } cipher ? Reveal(cipher) : null;

    private static bool IsSecretText(string text) => !text.Any(char.IsWhiteSpace) && !text.Any(char.IsControl);

    private byte[] Protect(string secret)
    {
        var plain = Encoding.UTF8.GetBytes(secret);
        try { return protector.Protect(plain, DataProtectionScope.LocalMachine); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private string Reveal(byte[] cipher)
    {
        var plain = protector.Unprotect(cipher, DataProtectionScope.LocalMachine);
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static bool IsValid(IntegrationSettings settings) =>
        (settings.Endpoint is null || OnAirDeskNetwork.IsEndpoint(settings.Endpoint)) &&
        (settings.ProtectedToken is null || settings.Endpoint is not null && settings.ProtectedToken.Length > 0) &&
        (!settings.OnAirDeskEnabled || settings.ProtectedToken is not null) &&
        settings.AzuraCast is null or { IsValid: true };
}

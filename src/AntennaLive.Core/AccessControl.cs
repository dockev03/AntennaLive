using System.Security.Cryptography;

namespace AntennaLive.Core;

/// <summary>Rôle de la session ouverte (PER-08). Le profil animateur ne modifie ni la configuration ni la médiathèque.</summary>
public enum AccessRole { Presenter, Admin }

/// <summary>
/// Droits qui se demandent. L'antenne n'en fait jamais partie : lancer, arrêter, la panique, charger ou changer de page
/// restent toujours possibles, quel que soit le rôle.
/// </summary>
public enum Permission { ChangeConfiguration, DeleteMedia, ManageProfiles }

public static class AccessPolicy
{
    public static bool Allows(AccessRole role, Permission permission) => role == AccessRole.Admin;
}

/// <summary>
/// Code à 6 chiffres (PER-08). Conservé sous forme de hash PBKDF2 salé, jamais en clair. Six chiffres ne résistent pas à une
/// attaque sur le fichier de la base : le code écarte l'usage involontaire au studio, il ne protège pas contre un accès au disque.
/// </summary>
public static class AccessCode
{
    public const int Length = 6;
    private const string Version = "v1";
    private const int Iterations = 120_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public static bool IsValid(string? code) =>
        code is { Length: Length } && code.All(static c => c is >= '0' and <= '9');

    public static string Hash(string code)
    {
        if (!IsValid(code))
            throw new ArgumentException("An access code is six digits.", nameof(code));
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(code, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
        return $"{Version}.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    /// <summary>Faux si le code est mal formé ou si la valeur enregistrée est illisible.</summary>
    public static bool Verify(string? code, string? stored)
    {
        if (!IsValid(code) || stored is null)
            return false;
        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != Version || !int.TryParse(parts[1], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int iterations) || iterations is < 1 or > 5_000_000)
            return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            if (salt.Length == 0 || expected.Length == 0)
                return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(code!, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>
/// Temporisation après des codes faux : les <see cref="FreeAttempts"/> premiers échecs sont gratuits, puis l'attente double
/// de 30 s jusqu'à 5 min. Un code juste remet le compteur à zéro. Réservé au thread de l'interface.
/// </summary>
public sealed class AccessLockout(TimeProvider time)
{
    public const int FreeAttempts = 3;
    public static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);

    private int failures;
    private long lockedAt;
    private TimeSpan delay;

    public int Failures => failures;

    /// <summary>Attente restante avant le prochain essai, nulle si on peut essayer.</summary>
    public TimeSpan Remaining
    {
        get
        {
            if (delay == TimeSpan.Zero)
                return TimeSpan.Zero;
            var left = delay - time.GetElapsedTime(lockedAt);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    public bool IsLocked => Remaining > TimeSpan.Zero;

    public void RegisterFailure()
    {
        failures++;
        if (failures <= FreeAttempts)
            return;
        double seconds = FirstDelay.TotalSeconds * Math.Pow(2, Math.Min(failures - FreeAttempts - 1, 10));
        delay = TimeSpan.FromSeconds(Math.Min(seconds, MaxDelay.TotalSeconds));
        lockedAt = time.GetTimestamp();
    }

    public void Reset()
    {
        failures = 0;
        delay = TimeSpan.Zero;
    }
}

/// <summary>
/// Session ouverte au studio : un profil animateur, éventuellement élevé en Admin. L'Admin retombe en Animateur après
/// <see cref="AdminIdle"/> sans action. Aucun état ici ne touche le moteur audio. Réservé au thread de l'interface.
/// </summary>
public sealed class AccessSession(TimeProvider time)
{
    public static readonly TimeSpan AdminIdle = TimeSpan.FromMinutes(10);

    private long lastActivity;

    public AccessRole Role { get; private set; } = AccessRole.Presenter;
    public long PresenterId { get; private set; }

    public event EventHandler? Changed;

    public bool Allows(Permission permission) => AccessPolicy.Allows(Role, permission);

    public void StartPresenter(long presenterId) => Set(AccessRole.Presenter, presenterId);

    public void StartAdmin(long presenterId) => Set(AccessRole.Admin, presenterId);

    /// <summary>Passe la session en cours en Admin, une fois le code Admin vérifié par l'appelant.</summary>
    public void Elevate() => Set(AccessRole.Admin, PresenterId);

    public void Demote() => Set(AccessRole.Presenter, PresenterId);

    /// <summary>Marque une action de l'utilisateur : repousse la retombée en Animateur.</summary>
    public void Touch() => lastActivity = time.GetTimestamp();

    /// <summary>À appeler périodiquement. Vrai si la session vient de retomber en Animateur.</summary>
    public bool ExpireIfIdle()
    {
        if (Role != AccessRole.Admin || time.GetElapsedTime(lastActivity) < AdminIdle)
            return false;
        Demote();
        return true;
    }

    private void Set(AccessRole role, long presenterId)
    {
        bool changed = Role != role || PresenterId != presenterId;
        Role = role;
        PresenterId = presenterId;
        Touch();
        if (changed)
            Changed?.Invoke(this, EventArgs.Empty);
    }
}

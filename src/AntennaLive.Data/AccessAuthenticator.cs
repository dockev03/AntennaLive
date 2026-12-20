using AntennaLive.Core;

namespace AntennaLive.Data;

public enum AccessAttempt { Granted, Wrong, Locked }

/// <summary>
/// Vérification des codes d'accès (PER-08, ADR-56), sans interface : temporisation après des codes faux, code Admin absent
/// = accès ouvert, remise à zéro par fichier. Réservé au thread de l'interface pour la temporisation.
/// </summary>
public sealed class AccessAuthenticator(AccessRepository repository, TimeProvider time)
{
    public const string ResetFlagName = "reset-admin.flag";

    private readonly AccessLockout lockout = new(time);
    private string? adminHash;

    public bool AdminCodeSet => adminHash is not null;

    public TimeSpan LockRemaining => lockout.Remaining;

    public int Failures => lockout.Failures;

    public async Task LoadAsync(CancellationToken token) =>
        adminHash = await repository.GetAdminCodeAsync(token).ConfigureAwait(false);

    /// <summary>
    /// Efface le code Admin si <see cref="ResetFlagName"/> est posé dans le dossier de données, application fermée. Le fichier
    /// est supprimé dans tous les cas. Vrai si un code a été effacé.
    /// </summary>
    public async Task<bool> ApplyResetFlagAsync(string directory, CancellationToken token)
    {
        var flag = Path.Combine(directory, ResetFlagName);
        if (!File.Exists(flag))
            return false;
        await repository.ClearAdminCodeAsync(token).ConfigureAwait(false);
        adminHash = null;
        File.Delete(flag);
        return true;
    }

    public async Task<AccessAttempt> VerifyAdminAsync(string code, CancellationToken token) =>
        adminHash is null ? AccessAttempt.Granted : await VerifyAsync(code, adminHash, token).ConfigureAwait(false);

    public async Task<AccessAttempt> VerifyPresenterAsync(long presenterId, string code, CancellationToken token)
    {
        string? hash = await repository.GetPresenterCodeAsync(presenterId, token).ConfigureAwait(false);
        return hash is null ? AccessAttempt.Granted : await VerifyAsync(code, hash, token).ConfigureAwait(false);
    }

    private async Task<AccessAttempt> VerifyAsync(string code, string hash, CancellationToken token)
    {
        if (lockout.IsLocked)
            return AccessAttempt.Locked;
        if (await Task.Run(() => AccessCode.Verify(code, hash), token).ConfigureAwait(false))
        {
            lockout.Reset();
            return AccessAttempt.Granted;
        }
        lockout.RegisterFailure();
        return AccessAttempt.Wrong;
    }

    public async Task SetAdminCodeAsync(string code, CancellationToken token)
    {
        string hash = await Task.Run(() => AccessCode.Hash(code), token).ConfigureAwait(false);
        await repository.SetAdminCodeAsync(hash, token).ConfigureAwait(false);
        adminHash = hash;
    }

    /// <summary>Un code nul retire celui du profil. Faux si le profil n'existe plus.</summary>
    public async Task<bool> SetPresenterCodeAsync(long presenterId, string? code, CancellationToken token)
    {
        string? hash = code is null ? null : await Task.Run(() => AccessCode.Hash(code), token).ConfigureAwait(false);
        return await repository.SetPresenterCodeAsync(presenterId, hash, token).ConfigureAwait(false);
    }
}

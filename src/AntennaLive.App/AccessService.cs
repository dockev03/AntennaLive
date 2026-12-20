using System.Windows;
using AntennaLive.Core;
using AntennaLive.Data;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Comptes et droits (PER-08, ADR-56) : vérifie les codes, tient la session ouverte et ses temporisations. Ne touche jamais
/// l'antenne : lancer, arrêter, la panique et le chargement ne passent pas ici. Tant qu'aucun code Admin n'existe, l'accès
/// est ouvert (sinon une installation neuve ou une base migrée serait verrouillée dehors).
/// </summary>
public sealed class AccessService
{
    /// <summary>
    /// Service de l'application en cours. Nul dans les tests de fenêtres qui n'ouvrent pas de session : tout est permis.
    /// L'application le renseigne toujours au démarrage, avant d'ouvrir une fenêtre.
    /// </summary>
    internal static AccessService? Current { get; set; }

    private readonly AccessRepository repository;
    private readonly AccessAuthenticator authenticator;

    public AccessService(AccessRepository repository, TimeProvider time)
    {
        this.repository = repository;
        authenticator = new AccessAuthenticator(repository, time);
        Session = new AccessSession(time);
    }

    public AccessSession Session { get; }

    public bool AdminCodeSet => authenticator.AdminCodeSet;

    public TimeSpan LockRemaining => authenticator.LockRemaining;

    /// <summary>Nom du profil de la session, rempli à l'ouverture.</summary>
    public string ProfileName { get; private set; } = "";

    /// <summary>Un code Admin absent compte comme accès ouvert, pour ne pas verrouiller le studio dehors.</summary>
    public Task LoadAsync(CancellationToken token) => authenticator.LoadAsync(token);

    public Task<List<AccessProfile>> ListProfilesAsync(CancellationToken token) => repository.ListProfilesAsync(token);

    public async Task<bool> ApplyResetFlagAsync(string directory, CancellationToken token)
    {
        bool reset = await authenticator.ApplyResetFlagAsync(directory, token).ConfigureAwait(false);
        if (reset)
            Log.Warning(AccessText.ResetDone);
        return reset;
    }

    public async Task<AccessAttempt> VerifyAdminAsync(string code, CancellationToken token) =>
        Logged(await authenticator.VerifyAdminAsync(code, token).ConfigureAwait(false));

    public async Task<AccessAttempt> VerifyPresenterAsync(long presenterId, string code, CancellationToken token) =>
        Logged(await authenticator.VerifyPresenterAsync(presenterId, code, token).ConfigureAwait(false));

    private AccessAttempt Logged(AccessAttempt result)
    {
        if (result == AccessAttempt.Wrong)
            Log.Warning("Code d'accès refusé ({Failures} échec(s) de suite)", authenticator.Failures);
        return result;
    }

    public Task SetAdminCodeAsync(string code, CancellationToken token) => authenticator.SetAdminCodeAsync(code, token);

    public Task<bool> SetPresenterCodeAsync(long presenterId, string? code, CancellationToken token) =>
        authenticator.SetPresenterCodeAsync(presenterId, code, token);

    /// <summary>
    /// Demande qui ouvre le studio (ou qui reprend la main) et ouvre la session. Faux si l'utilisateur renonce ou quitte.
    /// L'Admin ouvre le dernier profil de cart wall. Le profil choisi est mémorisé pour le cart wall. Aucun son n'est touché.
    /// </summary>
    internal async Task<bool> OpenSessionAsync(Window? owner, bool allowCancel, CartWallPreferences wall, CancellationToken token)
    {
        var profiles = await ListProfilesAsync(token);
        var dialog = new AccessDialog(this, profiles, allowCancel);
        if (owner is not null)
            dialog.Owner = owner;
        if (dialog.ShowDialog() != true || dialog.Choice is not { } choice)
            return false;
        var profile = profiles.FirstOrDefault(p => p.Id == (choice.PresenterId ?? wall.ProfileId)) ?? profiles[0];
        ProfileName = profile.Name;
        if (choice.PresenterId is null)
            Session.StartAdmin(profile.Id);
        else
            Session.StartPresenter(profile.Id);
        await wall.SaveProfileAsync(profile.Id, token);
        return true;
    }

    /// <summary>
    /// Vrai si la session a le droit, en demandant le code Admin à l'animateur sinon. La session reste Admin ensuite, jusqu'à
    /// dix minutes sans action. Sans service (tests de fenêtres), tout est permis.
    /// </summary>
    internal static bool Require(Window owner, Permission permission) =>
        Current is not { } access || access.Session.Allows(permission) || access.EnterAdmin(owner, explain: true);

    /// <summary>Demande le code Admin et élève la session. Faux si l'utilisateur renonce.</summary>
    internal bool EnterAdmin(Window owner, bool explain = false)
    {
        if (Session.Role == AccessRole.Admin)
            return true;
        if (AdminCodeSet)
        {
            var dialog = new AccessDialog(this, null, allowCancel: true, explain) { Owner = owner };
            if (dialog.ShowDialog() != true)
                return false;
        }
        Session.Elevate();
        return true;
    }
}

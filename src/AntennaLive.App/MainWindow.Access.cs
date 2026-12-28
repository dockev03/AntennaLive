using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AntennaLive.Core;

namespace AntennaLive.App;

/// <summary>Session Admin / Animateur (PER-08, ADR-56) : menu de session, retombée automatique, codes d'accès.</summary>
public partial class MainWindow
{
    private AccessService? access;
    private CartWallPreferences? accessWallPreferences;

    internal void InitializeAccess(AccessService service, CartWallPreferences wallPreferences)
    {
        access = service;
        accessWallPreferences = wallPreferences;
        service.Session.Changed += (_, _) => ShowSession();
        // Toute action sur n'importe quelle fenêtre repousse la retombée en Animateur ; rien ne passe par le thread audio.
        InputManager.Current.PreProcessInput += (_, _) =>
        {
            if (service.Session.Role == AccessRole.Admin)
                service.Session.Touch();
        };
        var idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        idle.Tick += (_, _) =>
        {
            if (service.Session.ExpireIfIdle())
                LayoutStatus.Text = AccessText.AdminFellBack;
        };
        idle.Start();
        Closed += (_, _) => idle.Stop();
        ShowSession();
    }

    private void ShowSession()
    {
        if (access is null)
            return;
        bool admin = access.Session.Role == AccessRole.Admin;
        SessionButton.Content = string.Format(System.Globalization.CultureInfo.CurrentCulture,
            admin ? AccessText.SessionAdmin : AccessText.SessionPresenter, access.ProfileName);
        AdminModeButton.Content = admin ? AccessText.LeaveAdmin : AccessText.EnterAdmin;
    }

    private async void SessionClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        if (access is null || accessWallPreferences is null)
            return;
        try
        {
            if (!await access.OpenSessionAsync(this, allowCancel: true, accessWallPreferences, lifetime.Token))
                return;
            // Un cart wall ouvert suit le profil choisi, sans couper ni lancer aucun son.
            if (cartWallModel is { } wall && wall.Presenters.FirstOrDefault(p => p.Id == access.Session.PresenterId) is { } item)
                wall.SelectedPresenter = item;
            ShowSession();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void AdminModeClick(object sender, RoutedEventArgs e)
    {
        LayoutMenu.IsOpen = false;
        if (access is null)
            return;
        if (access.Session.Role == AccessRole.Admin)
            access.Session.Demote();
        else
            access.EnterAdmin(this);
    }

    private void AccessCodesClick(object sender, RoutedEventArgs e)
    {
        if (access is not null && AccessService.Require(settingsWindow, Permission.ManageProfiles))
            new AccessCodesDialog(access) { Owner = settingsWindow }.ShowDialog();
    }
}

using System.Windows;
using AntennaLive.Core;
using AntennaLive.Data;

namespace AntennaLive.App;

/// <summary>Codes d'accès (PER-08) : code Admin et code de chaque profil animateur. Réservé à l'Admin.</summary>
public partial class AccessCodesDialog : Window
{
    private sealed record Item(long Id, string Name, bool HasCode)
    {
        public string Text => $"{Name}  ({(HasCode ? AccessText.Protected : AccessText.Open)})";
    }

    private readonly AccessService access;
    private readonly CancellationTokenSource lifetime = new();

    internal AccessCodesDialog(AccessService access)
    {
        InitializeComponent();
        this.access = access;
        Closed += (_, _) => lifetime.Cancel();
        Loaded += async (_, _) => await RefreshAsync(null);
    }

    private async Task RefreshAsync(long? select)
    {
        long? keep = select ?? (Profiles.SelectedItem as Item)?.Id;
        var items = (await access.ListProfilesAsync(lifetime.Token)).Select(p => new Item(p.Id, p.Name, p.HasCode)).ToList();
        Profiles.ItemsSource = items;
        Profiles.SelectedItem = items.FirstOrDefault(i => i.Id == keep) ?? items.FirstOrDefault();
        AdminState.Text = $"{AccessText.AdminCode} ({(access.AdminCodeSet ? AccessText.Protected : AccessText.Open)})";
    }

    private void ProfileChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) =>
        RemoveProfile.IsEnabled = (Profiles.SelectedItem as Item)?.HasCode == true;

    /// <summary>Le code saisi deux fois, ou le message d'erreur à afficher.</summary>
    internal static string? Check(string first, string second) =>
        !AccessCode.IsValid(first) ? AccessText.Invalid : first != second ? AccessText.Mismatch : null;

    private async void SetAdminClick(object sender, RoutedEventArgs e)
    {
        if (Check(AdminNew.Password, AdminConfirm.Password) is { } error)
        {
            Fail(error);
            return;
        }
        try
        {
            await access.SetAdminCodeAsync(AdminNew.Password, lifetime.Token);
            AdminNew.Clear();
            AdminConfirm.Clear();
            await RefreshAsync(null);
            Succeed(AccessText.Saved);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(AccessText.SaveError);
        }
    }

    private async void SetProfileClick(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is not Item item)
            return;
        if (Check(ProfileNew.Password, ProfileConfirm.Password) is { } error)
        {
            Fail(error);
            return;
        }
        await SaveProfileAsync(item, ProfileNew.Password, AccessText.Saved);
    }

    private async void RemoveProfileClick(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is Item item)
            await SaveProfileAsync(item, null, AccessText.Removed);
    }

    private async Task SaveProfileAsync(Item item, string? code, string done)
    {
        try
        {
            if (!await access.SetPresenterCodeAsync(item.Id, code, lifetime.Token))
            {
                Fail(AccessText.SaveError);
                return;
            }
            ProfileNew.Clear();
            ProfileConfirm.Clear();
            await RefreshAsync(item.Id);
            Succeed(done);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Fail(AccessText.SaveError);
        }
    }

    private void Fail(string text)
    {
        Message.Foreground = (System.Windows.Media.Brush)FindResource("ErrorTextBrush");
        Message.Text = text;
    }

    private void Succeed(string text)
    {
        Message.Foreground = (System.Windows.Media.Brush)FindResource("TextBrush");
        Message.Text = text;
    }
}

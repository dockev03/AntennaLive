using System.Globalization;
using System.Windows;

namespace AntennaLive.App;

public partial class IntegrationWindow : Window
{
    private readonly IntegrationPreferences preferences;
    private readonly CancellationTokenSource lifetime = new();
    private readonly WebhookPreferences webhookPreferences;
    private readonly WebhookService webhooks;
    private WebhookWindow? webhookWindow;

    internal IntegrationWindow(IntegrationPreferences preferences, WebhookPreferences webhookPreferences, WebhookService webhooks)
    {
        this.preferences = preferences;
        this.webhookPreferences = webhookPreferences;
        this.webhooks = webhooks;
        InitializeComponent();
        var current = preferences.Current;
        AzuraCastEnabled.IsChecked = current.AzuraCastEnabled;
        OnAirDeskEnabled.IsChecked = current.OnAirDeskEnabled;
        Address.Text = current.Endpoint?.AbsoluteUri ?? "";
        var azura = current.AzuraCastOrDefault;
        AzuraAddress.Text = azura.Endpoint?.AbsoluteUri ?? "";
        AzuraStation.Text = azura.Station;
        AzuraPoll.Text = azura.PollSeconds.ToString(CultureInfo.CurrentCulture);
        AzuraFailures.Text = azura.DegradedFailures.ToString(CultureInfo.CurrentCulture);
        AzuraDegraded.Text = azura.DegradedSeconds.ToString(CultureInfo.CurrentCulture);
        AzuraLiveAlert.Text = azura.LiveAlertSeconds.ToString(CultureInfo.CurrentCulture);
        MetadataMode.SelectedIndex = (int)azura.Metadata;
        var icecast = azura.IcecastOrDefault;
        IcecastAddress.Text = icecast.Endpoint?.AbsoluteUri ?? "";
        IcecastMount.Text = icecast.Mount;
        IcecastUser.Text = icecast.User;
        RefreshCredential();
        if (preferences.LoadFailed)
            Note.Text = IntegrationText.LoadError;
    }

    private void RefreshCredential()
    {
        SavedCredential.Visibility = preferences.Current.ProtectedToken is null ? Visibility.Collapsed : Visibility.Visible;
        SavedAzuraKey.Visibility = preferences.Current.AzuraCast?.ProtectedKey is null ? Visibility.Collapsed : Visibility.Visible;
        SavedIcecastPassword.Visibility = preferences.Current.AzuraCast?.Icecast?.ProtectedPassword is null
            ? Visibility.Collapsed : Visibility.Visible;
    }

    private AzuraCastInput? ReadAzuraCast() =>
        Number(AzuraPoll) is { } poll && Number(AzuraFailures) is { } failures && Number(AzuraDegraded) is { } degraded &&
        Number(AzuraLiveAlert) is { } alert
            ? new AzuraCastInput(AzuraAddress.Text, AzuraStation.Text, AzuraKey.Password, poll, failures, degraded, alert,
                (LiveMetadataMode)Math.Max(0, MetadataMode.SelectedIndex), IcecastAddress.Text, IcecastMount.Text, IcecastUser.Text,
                IcecastPassword.Password)
            : null;

    private static int? Number(System.Windows.Controls.TextBox box) =>
        int.TryParse(box.Text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out int value) ? value : null;

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        Editor.IsEnabled = false;
        var token = lifetime.Token;
        try
        {
            var azura = ReadAzuraCast();
            bool saved = azura is not null && await preferences.SaveAsync(AzuraCastEnabled.IsChecked == true,
                OnAirDeskEnabled.IsChecked == true, Address.Text, Credential.Password, azura, token);
            if (saved)
            {
                Credential.Clear();
                IcecastPassword.Clear();
                AzuraKey.Clear();
                RefreshCredential();
            }
            Note.Text = saved ? Strings.Saved : IntegrationText.InvalidInput + " " + AzuraCastText.Bounds;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Note.Text = Strings.SaveError; }
        finally { Editor.IsEnabled = true; }
    }

    private void WebhooksClick(object sender, RoutedEventArgs e)
    {
        if (webhookWindow is not null)
        {
            webhookWindow.Activate();
            return;
        }
        webhookWindow = new WebhookWindow(webhookPreferences, webhooks) { Owner = this };
        webhookWindow.Closed += (_, _) => webhookWindow = null;
        webhookWindow.Show();
    }

    protected override void OnClosed(EventArgs e)
    {
        Credential.Clear();
        IcecastPassword.Clear();
        AzuraKey.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}

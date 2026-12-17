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
        RefreshCredential();
        if (preferences.LoadFailed)
            Note.Text = IntegrationText.LoadError;
    }

    private void RefreshCredential() =>
        SavedCredential.Visibility = preferences.Current.ProtectedToken is null ? Visibility.Collapsed : Visibility.Visible;

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        Editor.IsEnabled = false;
        var token = lifetime.Token;
        try
        {
            bool saved = await preferences.SaveAsync(AzuraCastEnabled.IsChecked == true,
                OnAirDeskEnabled.IsChecked == true, Address.Text, Credential.Password, token);
            if (saved)
            {
                Credential.Clear();
                RefreshCredential();
            }
            Note.Text = saved ? Strings.Saved : IntegrationText.InvalidInput;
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
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}

using System.Globalization;
using System.Windows;

namespace AntennaLive.App;

public partial class IntegrationWindow : Window
{
    private readonly IntegrationPreferences preferences;
    private readonly CancellationTokenSource lifetime = new();
    private readonly WebhookPreferences webhookPreferences;
    private readonly WebhookService webhooks;
    private readonly OnAirDeskCatalogSync? catalog;
    private WebhookWindow? webhookWindow;
    private readonly Action<Window>? openH24Return;
    private readonly Action<Window>? openPortal;

    internal IntegrationWindow(IntegrationPreferences preferences, WebhookPreferences webhookPreferences,
        WebhookService webhooks, OnAirDeskCatalogSync? catalog, Action<Window>? openH24Return = null,
        Action<Window>? openPortal = null)
    {
        this.openH24Return = openH24Return;
        this.openPortal = openPortal;
        this.preferences = preferences;
        this.webhookPreferences = webhookPreferences;
        this.webhooks = webhooks;
        this.catalog = catalog;
        InitializeComponent();
        var current = preferences.Current;
        if (openPortal is null)
            PortalButton.Visibility = Visibility.Collapsed;
        if (openH24Return is null)
            H24ReturnButton.Visibility = Visibility.Collapsed;
        AzuraCastEnabled.IsChecked = current.AzuraCastEnabled;
        OnAirDeskEnabled.IsChecked = current.OnAirDeskEnabled;
        PublishCatalog.IsChecked = current.PublishOnAirDeskCatalog;
        ShareNotes.IsChecked = current.ShareOnAirDeskNotes;
        if (catalog is not null)
            catalog.StatusChanged += QueueCatalogStatus;
        RefreshCatalogStatus();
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

    private void QueueCatalogStatus() => Dispatcher.InvokeAsync(RefreshCatalogStatus);

    private void RefreshCatalogStatus()
    {
        CatalogStatus.Text = preferences.Current is { OnAirDeskEnabled: true, PublishOnAirDeskCatalog: true }
            ? CatalogStatusText(catalog?.Status) : "";
    }

    private static string CatalogStatusText(OnAirDeskCatalogStatus? status) => status switch
    {
        OnAirDeskCatalogStatus.Published => IntegrationText.CatalogPublished,
        OnAirDeskCatalogStatus.PublishedWithoutNotes => IntegrationText.CatalogWithoutNotes,
        OnAirDeskCatalogStatus.Offline => IntegrationText.CatalogOffline,
        OnAirDeskCatalogStatus.Unsupported => IntegrationText.CatalogUnsupported,
        OnAirDeskCatalogStatus.Refused => IntegrationText.CatalogRefused,
        OnAirDeskCatalogStatus.OutOfBounds => IntegrationText.CatalogOutOfBounds,
        _ => IntegrationText.CatalogPending
    };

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
                OnAirDeskEnabled.IsChecked == true, Address.Text, Credential.Password, azura, token,
                publishCatalog: PublishCatalog.IsChecked == true,
                shareNotes: ShareNotes.IsChecked == true);
            if (saved)
            {
                Credential.Clear();
                IcecastPassword.Clear();
                AzuraKey.Clear();
                RefreshCredential();
                RefreshCatalogStatus();
            }
            Note.Text = saved ? Strings.Saved : IntegrationText.InvalidInput + " " + AzuraCastText.Bounds;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Note.Text = Strings.SaveError; }
        finally { Editor.IsEnabled = true; }
    }

    /// <summary>Retour H24 (AZC-12) : réglage ouvert par la fenêtre principale, qui connaît la console et le routage.</summary>
    private void H24ReturnClick(object sender, RoutedEventArgs e) => openH24Return?.Invoke(this);

    private void PortalClick(object sender, RoutedEventArgs e) => openPortal?.Invoke(this);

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
        if (catalog is not null)
            catalog.StatusChanged -= QueueCatalogStatus;
        Credential.Clear();
        IcecastPassword.Clear();
        AzuraKey.Clear();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosed(e);
    }
}

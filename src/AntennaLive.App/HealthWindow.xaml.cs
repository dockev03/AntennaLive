using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using AntennaLive.Core;
using AntennaLive.Remote;
using Serilog;

namespace AntennaLive.App;

/// <summary>Réglage de la supervision (INS-14, ADR-83). Tout changement demande le mode Admin.</summary>
public partial class HealthWindow : Window
{
    private readonly HealthService service;
    private readonly HealthPreferences preferences;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly string program = Environment.ProcessPath ?? "";

    internal HealthWindow(HealthService service, HealthPreferences preferences)
    {
        this.service = service;
        this.preferences = preferences;
        InitializeComponent();
        EnabledBox.IsChecked = preferences.Current.Enabled;
        PortBox.Text = preferences.Current.Port.ToString(CultureInfo.InvariantCulture);
        timer.Tick += (_, _) => ShowState();
        Loaded += (_, _) => Run(async () =>
        {
            ShowState();
            timer.Start();
            await ShowFirewallAsync();
        });
        Closed += (_, _) =>
        {
            timer.Stop();
            TokenBox.Clear();
            lifetime.Cancel();
        };
    }

    private async void Run(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Log.Warning("Supervision : {ErrorType}", error.GetType().Name);
            Note.Text = RemoteText.Error;
        }
    }

    private void ShowState()
    {
        bool listening = service.Status == RemoteStatus.Listening;
        var (_, text, detail) = StudioBannerModel.HealthLight(service.Status);
        StatusLine.Text = $"{text} · {detail}";
        Listening.Visibility = listening ? Visibility.Visible : Visibility.Collapsed;
        if (listening && FingerprintBox.Text != service.Fingerprint)
        {
            FingerprintBox.Text = service.Fingerprint;
            Addresses.Text = string.Join(Environment.NewLine,
                RemoteNetwork.LocalAddresses().Select(address => $"https://{address}:{service.Port}/health"));
        }
    }

    private async Task ShowFirewallAsync()
    {
        int port = preferences.Current.Port;
        var rule = FirewallRule.Health(port);
        FirewallCommand.Text = WindowsFirewall.Command(program, rule);
        bool allowed = await WindowsFirewall.HasRuleAsync(program, rule, lifetime.Token);
        FirewallState.Text = allowed ? RemoteText.FirewallReady : RemoteText.FirewallMissing;
        FirewallButton.IsEnabled = !allowed;
    }

    private void ShowToken(string? token)
    {
        if (token is null)
            return;
        TokenBox.Text = token;
        TokenBox.Visibility = Visibility.Visible;
    }

    private bool TryReadPort(out int port)
    {
        if (int.TryParse(PortBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
            port is >= RemoteSettings.MinPort and <= RemoteSettings.MaxPort)
            return true;
        Note.Text = string.Format(CultureInfo.CurrentCulture, RemoteText.PortInvalid, RemoteSettings.MinPort, RemoteSettings.MaxPort);
        return false;
    }

    private void ApplyClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        Note.Text = "";
        if (!TryReadPort(out int port))
            return;
        bool enabled = EnabledBox.IsChecked == true;
        var rule = FirewallRule.Health(port);
        // La règle avant la première écoute : sinon Windows pose sa propre question, et un refus y crée une règle de blocage.
        if (enabled && !await WindowsFirewall.HasRuleAsync(program, rule, lifetime.Token) &&
            !await WindowsFirewall.AddRuleAsync(program, rule, lifetime.Token))
            Note.Text = RemoteText.FirewallRefused;
        ShowToken(await preferences.SaveAsync(enabled, port, newToken: false, lifetime.Token));
        await ShowFirewallAsync();
    });

    // Le renouvellement garde l'activation et le port enregistrés : la saisie en cours ne s'applique qu'avec Appliquer.
    private void TokenClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        var settings = preferences.Current;
        ShowToken(await preferences.SaveAsync(settings.Enabled, settings.Port, newToken: true, lifetime.Token));
    });

    private void FirewallClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        var rule = FirewallRule.Health(preferences.Current.Port);
        Note.Text = await WindowsFirewall.AddRuleAsync(program, rule, lifetime.Token) ? "" : RemoteText.FirewallRefused;
        await ShowFirewallAsync();
    });
}

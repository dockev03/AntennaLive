using System.Globalization;
using System.Windows;
using System.Windows.Threading;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Remote;
using Serilog;

namespace AntennaLive.App;

/// <summary>
/// Réglage de la télécommande (ANI-10, ADR-76). Activer, choisir le port, ouvrir le pare-feu et accorder un accès sans
/// échéance demandent le mode Admin ; appairer pour 12 h et couper un accès restent ouverts à l'animateur.
/// </summary>
public partial class RemoteWindow : Window
{
    private sealed record PageChoice(long Id, string Label);
    private sealed record DeviceRow(long Id, string Label);

    private readonly RemoteControlService service;
    private readonly RemotePreferences preferences;
    private readonly RemoteAccess access;
    private readonly CartWallRepository wall;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly string program = Environment.ProcessPath ?? "";
    private PairingCode? code;
    private IReadOnlyList<PageChoice> pages = [];

    internal RemoteWindow(RemoteControlService service, RemotePreferences preferences, RemoteAccess access, CartWallRepository wall)
    {
        this.service = service;
        this.preferences = preferences;
        this.access = access;
        this.wall = wall;
        InitializeComponent();
        EnabledBox.IsChecked = preferences.Current.Enabled;
        PortBox.Text = preferences.Current.Port.ToString(CultureInfo.InvariantCulture);
        NameBox.Text = RemoteText.DefaultDevice;
        timer.Tick += (_, _) => ShowState();
        Loaded += (_, _) => Run(async () =>
        {
            ShowState();
            timer.Start();
            await LoadPagesAsync();
            await ShowFirewallAsync();
        });
        Closed += (_, _) =>
        {
            timer.Stop();
            access.CancelCode(); // Un code que plus personne ne voit ne doit plus servir.
            lifetime.Cancel();
        };
    }

    private async void Run(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            Log.Warning("Télécommande : {ErrorType}", error.GetType().Name);
            Note.Text = RemoteText.Error;
        }
    }

    private async Task LoadPagesAsync()
    {
        var choices = new List<PageChoice>();
        foreach (var presenter in await wall.ListPresentersAsync(lifetime.Token))
        {
            foreach (var page in await wall.ListPagesAsync(presenter.Id, lifetime.Token))
                choices.Add(new PageChoice(page.Id, $"{presenter.Name} · {page.Name}"));
        }
        pages = choices;
        PageBox.ItemsSource = pages;
        PageBox.SelectedIndex = pages.Count > 0 ? 0 : -1;
        ShowState();
    }

    private void ShowState()
    {
        bool listening = service.Status == RemoteStatus.Listening;
        var (_, text, detail) = StudioBannerModel.RemoteLight(service.Status);
        StatusLine.Text = $"{text} · {detail}";
        Listening.Visibility = listening ? Visibility.Visible : Visibility.Collapsed;
        Pairing.IsEnabled = listening;
        if (listening && FingerprintBox.Text != service.Fingerprint)
        {
            FingerprintBox.Text = service.Fingerprint;
            Addresses.Text = string.Join(Environment.NewLine,
                RemoteNetwork.LocalAddresses().Select(address => $"https://{address}:{service.Port}"));
        }

        if (code is { } shown)
        {
            var left = shown.Expires - DateTimeOffset.UtcNow;
            if (access.HasPendingCode && left > TimeSpan.Zero)
                CodeNote.Text = string.Format(CultureInfo.CurrentCulture, RemoteText.CodeLeft, RundownRow.FormatDuration(left));
            else
            {
                CodeNote.Text = left > TimeSpan.Zero ? RemoteText.CodeUsed : RemoteText.CodeExpired;
                CodeText.Visibility = Visibility.Collapsed;
                code = null;
            }
        }

        DeviceRow[] rows = [.. access.Devices.Select(device => new DeviceRow(device.Id, string.Format(CultureInfo.CurrentCulture,
            RemoteText.Device, device.Name, pages.FirstOrDefault(p => p.Id == device.PageId)?.Label ?? "?",
            device.ExpiresUtc is { } end
                ? string.Format(CultureInfo.CurrentCulture, RemoteText.Until, end.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
                : RemoteText.NoEnd)))];
        // La liste n'est refaite que si elle change : un bouton Couper ne disparaît pas sous le doigt.
        if (DeviceList.ItemsSource is not DeviceRow[] before || !before.SequenceEqual(rows))
            DeviceList.ItemsSource = rows;
        NoDevice.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ShowFirewallAsync()
    {
        int port = preferences.Current.Port;
        FirewallCommand.Text = WindowsFirewall.Command(program, port);
        bool allowed = await WindowsFirewall.HasRuleAsync(program, port, lifetime.Token);
        FirewallState.Text = allowed ? RemoteText.FirewallReady : RemoteText.FirewallMissing;
        FirewallButton.IsEnabled = !allowed;
    }

    private void ApplyClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        Note.Text = "";
        bool enabled = EnabledBox.IsChecked == true;
        if (!int.TryParse(PortBox.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int port) ||
            port is < RemoteSettings.MinPort or > RemoteSettings.MaxPort)
        {
            Note.Text = string.Format(CultureInfo.CurrentCulture, RemoteText.PortInvalid, RemoteSettings.MinPort, RemoteSettings.MaxPort);
            return;
        }
        // La règle avant la première écoute : sinon Windows pose sa propre question, et un refus y crée une règle de blocage.
        if (enabled && !await WindowsFirewall.HasRuleAsync(program, port, lifetime.Token) &&
            !await WindowsFirewall.AddRuleAsync(program, port, lifetime.Token))
            Note.Text = RemoteText.FirewallRefused;
        await preferences.SaveAsync(enabled, port, lifetime.Token);
        await ShowFirewallAsync();
    });

    private void FirewallClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        Note.Text = await WindowsFirewall.AddRuleAsync(program, preferences.Current.Port, lifetime.Token) ? "" : RemoteText.FirewallRefused;
        await ShowFirewallAsync();
    });

    private void CodeClick(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0 || PageBox.SelectedItem is not PageChoice page)
        {
            CodeNote.Text = RemoteText.PairIncomplete;
            return;
        }
        bool permanent = PermanentBox.IsChecked == true;
        if (permanent && !AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        code = access.CreateCode(name, page.Id, permanent);
        CodeText.Text = code.Code;
        CodeText.Visibility = Visibility.Visible;
        ShowState();
    }

    private void RevokeClick(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (sender is FrameworkElement { DataContext: DeviceRow device })
        {
            await access.RevokeAsync(device.Id, lifetime.Token);
            ShowState();
        }
    });
}

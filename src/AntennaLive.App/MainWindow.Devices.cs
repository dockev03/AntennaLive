using AntennaLive.Core;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Cartes du mixage interne et état du casque (AUD-10, ADR-30).</summary>
public partial class MainWindow
{
    private sealed record DeviceOption(AudioDevice? Device, string Label)
    {
        public override string ToString() => Label; // Lu par les lecteurs d'écran.
    }

    private MixDevicePreferences mixDevices = null!;
    private string shownPreviewReason = "";

    private async Task LoadDevicesAsync(CancellationToken token)
    {
        mixDevices = new MixDevicePreferences(rundownSettings, output);
        bool valid = await mixDevices.LoadAsync(token);
        bool listed = await ListDevicesAsync(output.Devices, token);
        ShowDeviceMessage(!valid ? DeviceText.LoadError : !listed ? DeviceText.ListError : "", "ErrorTextBrush");
        DeviceSettings.IsExpanded = !valid;
    }

    private async Task<bool> ListDevicesAsync(MixDevices selected, CancellationToken token)
    {
        IReadOnlyList<AudioDevice> found = [];
        bool listed = true;
        try
        {
            found = await output.ListDevicesAsync(token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            listed = false; // Service audio de Windows arrêté : les choix enregistrés restent visibles.
        }
        Fill(ProgramDevice, found, selected.Program, DeviceText.WindowsDefault);
        Fill(HeadphoneDevice, found, selected.Headphones, DeviceText.None);
        Fill(BackupDevice, found, selected.Backup, DeviceText.None);
        return listed;
    }

    private static void Fill(ComboBox picker, IReadOnlyList<AudioDevice> found, AudioDevice? selected, string empty)
    {
        List<DeviceOption> options = [new(null, empty), .. found.Select(device => new DeviceOption(device, device.Name))];
        int index = selected is null ? 0 : options.FindIndex(option => selected.IsSameAs(option.Device));
        if (index < 0)
        {
            index = options.Count;
            options.Add(new(selected, string.Format(DeviceText.Absent, selected!.Name)));
        }
        picker.ItemsSource = options;
        picker.SelectedIndex = index;
    }

    private MixDevices ChosenDevices() => new(Chosen(ProgramDevice), Chosen(HeadphoneDevice), Chosen(BackupDevice));

    private static AudioDevice? Chosen(ComboBox picker) => (picker.SelectedItem as DeviceOption)?.Device;

    private void ShowDeviceMessage(string text, string brush)
    {
        DeviceStatus.Foreground = Themed(brush);
        DeviceStatus.Text = text;
    }

    private async void RefreshDevicesClick(object sender, RoutedEventArgs e)
    {
        DeviceEditor.IsEnabled = false;
        try
        {
            bool listed = await ListDevicesAsync(ChosenDevices(), lifetime.Token);
            ShowDeviceMessage(listed ? "" : DeviceText.ListError, "ErrorTextBrush");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { DeviceEditor.IsEnabled = true; }
    }

    private async void SaveDevicesClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        DeviceEditor.IsEnabled = false;
        try
        {
            var chosen = ChosenDevices();
            // « Windows par défaut » est contrôlé avec la carte du moment, et de nouveau à chaque ouverture.
            var actual = chosen.Program is null
                ? chosen with { Program = await output.DefaultDeviceAsync(lifetime.Token) } : chosen;
            string problem = chosen.Headphones is null && chosen.Backup is not null ? DeviceText.BackupAlone
                : chosen.HasDuplicate ? DeviceText.Duplicate
                : actual.HasDuplicate ? DeviceText.DuplicateDefault : "";
            if (problem != "")
            {
                ShowDeviceMessage(problem, "ErrorTextBrush");
                return;
            }
            await mixDevices.SaveAsync(chosen, lifetime.Token);
            ShowDeviceMessage(actual.SharesAdapter ? DeviceText.SharedAdapter : Strings.Saved,
                actual.SharesAdapter ? "WarningBrush" : "AccentBrush");
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { ShowDeviceMessage(Strings.SaveError, "ErrorTextBrush"); }
        finally { DeviceEditor.IsEnabled = true; }
    }

    /// <summary>Voyant du casque et disponibilité de la pré-écoute, dans cette fenêtre et dans la médiathèque.</summary>
    private void RefreshHeadphones()
    {
        var state = output.Headphones;
        var (text, brush) = state switch
        {
            HeadphoneState.Main => (string.Format(DeviceText.HeadphonesMain, output.Devices.Headphones?.Name), "MutedBrush"),
            HeadphoneState.Backup => (string.Format(DeviceText.HeadphonesBackup, output.Devices.Backup?.Name), "WarningBrush"),
            HeadphoneState.Missing => (DeviceText.HeadphonesMissing, "ErrorTextBrush"),
            HeadphoneState.Refused => (DeviceText.HeadphonesRefused, "ErrorTextBrush"),
            _ => ("", "MutedBrush")
        };
        if (HeadphoneStatus.Text != text)
        {
            HeadphoneStatus.Text = text;
            HeadphoneStatus.Foreground = Themed(brush);
        }
        string program = output.ProgramDevice is { } device ? string.Format(DeviceText.ProgramActive, device.Name) : "";
        if (ProgramDeviceStatus.Text != program)
            ProgramDeviceStatus.Text = program;
        MixDevicesPanel.Visibility = program == "" ? Visibility.Collapsed : Visibility.Visible;
        RefreshLatency();

        bool available = output.IsAudible(PlayerId.Preview);
        // La raison de l'indisponibilité reste affichée, pas seulement en info-bulle (PER-02).
        string reason = available || output.Mode == OutputMode.Offline ? "" : StudioPreview.Unavailable(output);
        if (reason != "")
            RundownPflStatus.Text = reason;
        else if (RundownPflStatus.Text == shownPreviewReason)
            RundownPflStatus.Text = "";
        shownPreviewReason = reason;
        RundownPfl.IsEnabled = available && RundownList.SelectedItem is RundownRow { IsPlayable: true };
        RundownPflStop.IsEnabled = available;
        library?.ShowPreviewAvailability(available, StudioPreview.Unavailable(output));
    }
}

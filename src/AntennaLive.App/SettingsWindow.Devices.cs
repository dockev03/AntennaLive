using AntennaLive.Core;
using System.Windows;
using System.Windows.Controls;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Rubrique Son : cartes du mixage interne (AUD-10, ADR-30).</summary>
public partial class SettingsWindow
{
    private sealed record DeviceOption(AudioDevice? Device, string Label)
    {
        public override string ToString() => Label; // Lu par les lecteurs d'écran.
    }

    private readonly MixDevicePreferences mixDevices;

    private async Task LoadDevicesAsync(CancellationToken token)
    {
        bool valid = await mixDevices.LoadAsync(token);
        bool listed = await ListDevicesAsync(output.Devices, token);
        ShowDeviceMessage(!valid ? DeviceText.LoadError : !listed ? DeviceText.ListError : "", "ErrorTextBrush");
        if (!valid)
            Warn(DeviceEditor, SoundItem);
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

    private void RefreshDevicesClick(object sender, RoutedEventArgs e) => RelistDevices(ChosenDevices());

    private async void RelistDevices(MixDevices selected)
    {
        DeviceEditor.IsEnabled = false;
        try
        {
            bool listed = await ListDevicesAsync(selected, closing);
            ShowDeviceMessage(listed ? "" : DeviceText.ListError, "ErrorTextBrush");
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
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
                ? chosen with { Program = await output.DefaultDeviceAsync(closing) } : chosen;
            string problem = chosen.Headphones is null && chosen.Backup is not null ? DeviceText.BackupAlone
                : chosen.HasDuplicate ? DeviceText.Duplicate
                : actual.HasDuplicate ? DeviceText.DuplicateDefault : "";
            if (problem != "")
            {
                ShowDeviceMessage(problem, "ErrorTextBrush");
                return;
            }
            await mixDevices.SaveAsync(chosen, closing);
            ClearWarning(DeviceEditor);
            ShowDeviceMessage(actual.SharesAdapter ? DeviceText.SharedAdapter : Strings.Saved,
                actual.SharesAdapter ? "WarningBrush" : "AccentBrush");
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception) { ShowDeviceMessage(Strings.SaveError, "ErrorTextBrush"); }
        finally { DeviceEditor.IsEnabled = true; }
    }
}

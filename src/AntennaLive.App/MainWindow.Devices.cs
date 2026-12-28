using System.Windows;
using AntennaLive.Audio;

namespace AntennaLive.App;

/// <summary>Cartes ouvertes et état du casque (AUD-10, ADR-30). Le choix des cartes est dans <see cref="SettingsWindow"/>.</summary>
public partial class MainWindow
{
    private string shownPreviewReason = "";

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
        settingsWindow.RefreshLatency();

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

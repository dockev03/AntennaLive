using AntennaLive.Core;
using System.Text.Json;
using System.Windows;
using AntennaLive.Audio;
using Serilog;

namespace AntennaLive.App;

public partial class MainWindow
{
    private const string SilenceSettingKey = "audio.silence.v1";
    private static readonly TimeSpan ProgramSilenceCooldown = TimeSpan.FromSeconds(1);
    private bool silenceHandled;
    private bool backupWasPlaying;
    private long? backupEndedAt;
    private int silenceGeneration;

    private async Task LoadSilenceAsync(CancellationToken token)
    {
        var saved = new SilenceSettings();
        try
        {
            if (await rundownSettings.GetAsync(SilenceSettingKey, token) is { } json)
                saved = JsonSerializer.Deserialize<SilenceSettings>(json) is { IsValid: true } valid
                    ? valid : throw new JsonException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warning("Surveillance du programme : réglage illisible ({ErrorType})", ex.GetType().Name);
            SilenceStatus.Text = SilenceText.InvalidStored;
            SilenceEditor.IsExpanded = true;
        }
        SilenceEnabled.IsChecked = saved.Enabled;
        SilenceThreshold.Text = saved.ThresholdDb.ToString();
        SilenceSeconds.Text = saved.Seconds.ToString();
        SilencePair.ItemsSource = Enumerable.Range(0, RoutingMatrix.ChannelCount / 2)
            .Select(i => string.Format(Strings.Pair, 2 * i + 1, 2 * i + 2)).ToArray();
        SilencePair.SelectedIndex = saved.UsbPair / 2;
        output.ConfigureSilence(saved);
        RefreshSilence();
    }

    private async void SaveSilenceClick(object sender, RoutedEventArgs e)
    {
        if (!AccessService.Require(this, Permission.ChangeConfiguration))
            return;
        if (!int.TryParse(SilenceThreshold.Text, out int threshold) || !int.TryParse(SilenceSeconds.Text, out int seconds) ||
            new SilenceSettings(SilenceEnabled.IsChecked == true, threshold, seconds, 2 * SilencePair.SelectedIndex + 1)
                is not { IsValid: true } selected)
        {
            SilenceStatus.Text = SilenceText.Invalid;
            return;
        }

        SilenceFields.IsEnabled = false;
        try
        {
            await rundownSettings.SetAsync(SilenceSettingKey, JsonSerializer.Serialize(selected), lifetime.Token);
            Interlocked.Increment(ref silenceGeneration);
            silenceHandled = false;
            output.ConfigureSilence(selected);
            RefreshSilence();
            SilenceStatus.Text = Strings.Saved;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception) { SilenceStatus.Text = Strings.SaveError; }
        finally { SilenceFields.IsEnabled = true; }
    }

    private void ResetSilence()
    {
        Interlocked.Increment(ref silenceGeneration);
        silenceHandled = backupWasPlaying = false;
        backupEndedAt = null;
        output.ResetSilence();
    }

    private void RefreshSilence()
    {
        if (panic.Phase == PanicPhase.Backup)
        {
            backupWasPlaying = true;
            backupEndedAt = null;
        }
        else if (panic.Phase == PanicPhase.Idle && backupWasPlaying)
        {
            backupWasPlaying = false;
            backupEndedAt = time.GetTimestamp();
        }

        // Let the stop fade and buffered output pass before qualifying the next programme signal.
        if (backupEndedAt is { } ended)
        {
            if (time.GetElapsedTime(ended) < panicFade.StopFade + ProgramSilenceCooldown)
            {
                bannerModel.SetSilence(output.Silence.Enabled ? ProgramSilence.WaitingForSignal : ProgramSilence.Off, false);
                return;
            }
            ResetSilence();
        }

        var state = output.ReadSilence();
        if (panic.Phase == PanicPhase.Idle && state == ProgramSilence.Monitoring)
            silenceHandled = false;
        bannerModel.SetSilence(state, silenceHandled && panic.Phase != PanicPhase.Idle);
        if (state != ProgramSilence.Detected || silenceHandled || panic.Phase != PanicPhase.Idle)
            return;

        silenceHandled = true;
        int generation = Volatile.Read(ref silenceGeneration);
        _ = StartSilenceBackupAsync(generation);
    }

    private async Task StartSilenceBackupAsync(int generation)
    {
        Log.Warning("Blanc d'antenne détecté");
        try
        {
            await panic.TriggerForSilenceAsync(() => generation == Volatile.Read(ref silenceGeneration) &&
                output.ReadSilence() == ProgramSilence.Detected, lifetime.Token);
        }
        catch (Exception ex)
        {
            Log.Warning("Secours automatique : échec ({ErrorType})", ex.GetType().Name);
        }
    }
}

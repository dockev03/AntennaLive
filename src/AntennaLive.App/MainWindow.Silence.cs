using AntennaLive.Core;
using AntennaLive.Audio;
using Serilog;

namespace AntennaLive.App;

public partial class MainWindow
{
    private static readonly TimeSpan ProgramSilenceCooldown = TimeSpan.FromSeconds(1);
    private bool silenceHandled;
    private bool backupWasPlaying;
    private long? backupEndedAt;
    private int silenceGeneration;

    /// <summary>Réglage chargé ou enregistré : la surveillance repart de zéro.</summary>
    private void ApplySilence(SilenceSettings settings)
    {
        Interlocked.Increment(ref silenceGeneration);
        silenceHandled = false;
        output.ConfigureSilence(settings);
        RefreshSilence();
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

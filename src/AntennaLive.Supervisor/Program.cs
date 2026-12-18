using System.Diagnostics;
using System.Resources;
using System.Runtime.InteropServices;

namespace AntennaLive.Supervisor;

internal static partial class Program
{
    private static async Task Main()
    {
        using var instance = new Mutex(false, @"Local\AntennaLive.Supervisor", out var created);
        if (!created)
            return;

        try
        {
            await RunAsync(TimeProvider.System);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowFailure();
        }
    }

    private static async Task RunAsync(TimeProvider time)
    {
        var retries = new RestartBudget(time);
        var app = Path.Combine(AppContext.BaseDirectory, "AntennaLive.App.exe");
        while (true)
        {
            using var child = Process.Start(new ProcessStartInfo(app, StudioProcessContract.SupervisedArgument))
                ?? throw new InvalidOperationException("Studio process missing.");
            await child.WaitForExitAsync();
            switch (child.ExitCode)
            {
                case 0:
                case StudioProcessContract.StartupFailed:
                    return;
                case StudioProcessContract.Restart:
                    continue;
            }

            if (!retries.CanRetry())
            {
                ShowFailure();
                return;
            }

            await Task.Delay(RestartBudget.Delay, time);
            retries.RecordRetry();
        }
    }

    private static void ShowFailure()
    {
        var resources = new ResourceManager("AntennaLive.Supervisor.Strings", typeof(Program).Assembly);
        MessageBox(0, resources.GetString("RestartFailed")!, "AntennaLive", 0x10);
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint window, string text, string caption, uint type);
}

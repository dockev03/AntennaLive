using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace AntennaLive.App;

/// <summary>
/// Règle entrante de la télécommande (ADR-76) : ce programme, ce port, réseau privé et sous-réseau local seulement. La créer
/// demande une élévation Windows, une seule fois ; le studio lui-même ne tourne jamais en administrateur.
/// </summary>
internal static class WindowsFirewall
{
    private static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    internal static string RuleName(int port) => $"AntennaLive Remote {port}";

    internal static string AddArguments(string program, int port) =>
        $"advfirewall firewall add rule name=\"{RuleName(port)}\" dir=in action=allow program=\"{program}\" " +
        $"protocol=TCP localport={port} profile=private remoteip=localsubnet";

    /// <summary>Commande complète, à transmettre au service informatique si le poste interdit l'élévation.</summary>
    internal static string Command(string program, int port) => $"netsh {AddArguments(program, port)}";

    /// <summary>Vrai si la règle existe pour ce programme ; un ancien dossier d'installation ne compte pas.</summary>
    internal static async Task<bool> HasRuleAsync(string program, int port, CancellationToken token)
    {
        using var process = Process.Start(new ProcessStartInfo(Netsh,
            $"advfirewall firewall show rule name=\"{RuleName(port)}\" verbose")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        });
        if (process is null)
            return false;
        string output = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        // La console n'écrit pas les accents en Unicode : un chemin accentué ne se compare pas.
        return process.ExitCode == 0 && (!program.All(char.IsAscii) || output.Contains(program, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Demande l'élévation puis crée la règle. Faux si l'utilisateur refuse ou si Windows échoue.</summary>
    internal static async Task<bool> AddRuleAsync(string program, int port, CancellationToken token)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Netsh, AddArguments(program, port))
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (process is null)
                return false;
            await process.WaitForExitAsync(token);
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace AntennaLive.App;

/// <summary>Règle entrante à créer : son nom, son port et les adresses autorisées à la joindre.</summary>
internal sealed record FirewallRule(string Name, int Port, string RemoteIp)
{
    public static FirewallRule Remote(int port) => new($"AntennaLive Remote {port}", port, "localsubnet");

    /// <summary>La sonde peut être sur un autre réseau interne (VLAN) : toutes les plages privées, derrière un jeton (ADR-83).</summary>
    public static FirewallRule Health(int port) =>
        new($"AntennaLive Health {port}", port, "10.0.0.0/8,172.16.0.0/12,192.168.0.0/16");
}

/// <summary>
/// Règle entrante de la télécommande (ADR-76) et de la supervision (ADR-83) : ce programme, ce port et le réseau privé seulement. La créer
/// demande une élévation Windows, une seule fois ; le studio lui-même ne tourne jamais en administrateur.
/// </summary>
internal static class WindowsFirewall
{
    private static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    internal static string RuleName(int port) => FirewallRule.Remote(port).Name;

    internal static string AddArguments(string program, FirewallRule rule) =>
        $"advfirewall firewall add rule name=\"{rule.Name}\" dir=in action=allow program=\"{program}\" " +
        $"protocol=TCP localport={rule.Port} profile=private remoteip={rule.RemoteIp}";

    internal static string AddArguments(string program, int port) => AddArguments(program, FirewallRule.Remote(port));

    /// <summary>Commande complète, à transmettre au service informatique si le poste interdit l'élévation.</summary>
    internal static string Command(string program, FirewallRule rule) => $"netsh {AddArguments(program, rule)}";

    internal static string Command(string program, int port) => Command(program, FirewallRule.Remote(port));

    internal static Task<bool> HasRuleAsync(string program, int port, CancellationToken token) =>
        HasRuleAsync(program, FirewallRule.Remote(port), token);

    internal static Task<bool> AddRuleAsync(string program, int port, CancellationToken token) =>
        AddRuleAsync(program, FirewallRule.Remote(port), token);

    /// <summary>Vrai si la règle existe pour ce programme ; un ancien dossier d'installation ne compte pas.</summary>
    internal static async Task<bool> HasRuleAsync(string program, FirewallRule rule, CancellationToken token)
    {
        using var process = Process.Start(new ProcessStartInfo(Netsh,
            $"advfirewall firewall show rule name=\"{rule.Name}\" verbose")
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
    internal static async Task<bool> AddRuleAsync(string program, FirewallRule rule, CancellationToken token)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Netsh, AddArguments(program, rule))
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

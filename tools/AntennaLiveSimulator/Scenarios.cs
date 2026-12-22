namespace AntennaLive.Tools.FakeStudio;

/// <summary>
/// Enchaînements sans clavier pour les essais de bout en bout d'OnAir-Desk. Chaque étape est tenue quelques secondes,
/// le temps de vérifier l'écran. Code de sortie 0 si tout a été accepté, 1 sinon.
/// </summary>
public static class Scenarios
{
    public static readonly IReadOnlyList<string> Names = ["direct", "conducteur"];

    public static async Task<int> RunAsync(SimulatorSession session, string name, TimeSpan step,
        Func<TimeSpan, CancellationToken, Task> delay, Action<string> write, CancellationToken cancellationToken)
    {
        async Task PlayAsync(string command)
        {
            write("> " + command);
            if (await SimulatorCommands.ExecuteAsync(session, command, cancellationToken).ConfigureAwait(false) is { Length: > 0 } answer)
                write(answer);
            var remaining = step;
            while (true)
            {
                await session.TickAsync(cancellationToken).ConfigureAwait(false);
                if (remaining <= TimeSpan.Zero)
                    return;
                var wait = remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1);
                await delay(wait, cancellationToken).ConfigureAwait(false);
                remaining -= wait;
            }
        }

        List<string> commands;
        if (name == "conducteur")
        {
            if (!await session.LoadRundownAsync(cancellationToken).ConfigureAwait(false))
                return 1;
            commands = ["direct on", .. Enumerable.Repeat("suivant", session.AudioLines)];
        }
        else
        {
            commands = ["direct on", "suivant", "suivant", "micro on", "micro off", "pause", "reprise", "avance 30", "suivant"];
        }
        foreach (string command in (List<string>)[.. commands, "arret", "direct off"])
            await PlayAsync(command).ConfigureAwait(false);
        return session.Failed || session.PendingPlays > 0 ? 1 : 0;
    }
}

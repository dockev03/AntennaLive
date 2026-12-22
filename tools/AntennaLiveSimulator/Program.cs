using System.Globalization;
using System.Text;
using System.Threading.Channels;
using AntennaLive.Integrations.OnAirDesk;
using AntennaLive.Tools.FakeStudio;

Console.OutputEncoding = Encoding.UTF8;
Uri? endpoint = null;
string? scenario = null;
int step = 5;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--url" when i + 1 < args.Length && Uri.TryCreate(args[i + 1], UriKind.Absolute, out var url):
            endpoint = url;
            i++;
            break;
        case "--scenario" when i + 1 < args.Length && Scenarios.Names.Contains(args[i + 1]):
            scenario = args[++i];
            break;
        case "--pas" when i + 1 < args.Length &&
            int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value is > 0 and <= 600:
            step = value;
            i++;
            break;
        default:
            Console.WriteLine(SimulatorText.Usage);
            return 2;
    }
}

// Le jeton vient de l'environnement, jamais de la ligne de commande (visible dans la liste des processus).
string? token = Environment.GetEnvironmentVariable("ONAIRDESK_SIM_TOKEN")?.Trim();
if (!OnAirDeskNetwork.IsEndpoint(endpoint) || string.IsNullOrEmpty(token))
{
    Console.WriteLine(SimulatorText.Usage);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};
var time = TimeProvider.System;
using var transport = new OnAirDeskHttpTransport(time);
var session = new SimulatorSession(transport, transport, transport, endpoint!, token, time, Console.WriteLine);
Console.WriteLine(SimulatorText.Warning);
try
{
    if (scenario is not null)
    {
        int code = await Scenarios.RunAsync(session, scenario, TimeSpan.FromSeconds(step),
            (wait, cancellation) => Task.Delay(wait, time, cancellation), Console.WriteLine, stop.Token);
        Console.WriteLine(code == 0 ? SimulatorText.ScenarioPassed : SimulatorText.ScenarioFailed);
        return code;
    }

    Console.WriteLine(SimulatorText.Help);
    // La saisie bloque son propre fil ; commandes et envois restent sur celui-ci.
    var lines = Channel.CreateUnbounded<string>();
    _ = Task.Run(() =>
    {
        while (Console.ReadLine() is { } line)
            lines.Writer.TryWrite(line);
        lines.Writer.TryComplete();
    });
    while (!lines.Reader.Completion.IsCompleted)
    {
        while (lines.Reader.TryRead(out var line))
        {
            if (await SimulatorCommands.ExecuteAsync(session, line, stop.Token) is not { } answer)
                return 0;
            if (answer.Length > 0)
                Console.WriteLine(answer);
        }
        await session.TickAsync(stop.Token);
        await Task.Delay(TimeSpan.FromSeconds(1), time, stop.Token);
    }
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    return scenario is null ? 0 : 1;
}
return 0;

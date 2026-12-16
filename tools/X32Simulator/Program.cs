using System.Net;
using System.Net.Sockets;
using System.Text;
using AntennaLive.Integrations.X32;
using AntennaLive.X32Simulator;

Console.OutputEncoding = Encoding.UTF8;
if (args is not ([] or ["--reseau"]))
{
    Console.WriteLine(SimulatorText.Usage);
    return 1;
}

bool exposed = args.Length == 1;
X32SimulatorServer server;
try
{
    server = new X32SimulatorServer(new IPEndPoint(exposed ? IPAddress.Any : IPAddress.Loopback, X32Client.Port), TimeProvider.System);
}
catch (SocketException)
{
    Console.WriteLine(string.Format(SimulatorText.BindError, X32Client.Port));
    return 1;
}

await using (server)
{
    Console.WriteLine(string.Format(SimulatorText.Listening, server.EndPoint));
    if (exposed)
        Console.WriteLine(SimulatorText.Exposed);
    Console.WriteLine(SimulatorText.Help);
    while (Console.ReadLine() is { } line && SimulatorCommands.Execute(server, line) is { } answer)
        Console.WriteLine(answer);
}
return 0;

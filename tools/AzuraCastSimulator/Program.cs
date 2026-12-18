using System.Globalization;
using System.Net;
using System.Text;
using AntennaLive.Tools.AzuraCast;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

Console.OutputEncoding = Encoding.UTF8;
bool exposed = false;
int port = 8443;
string shortcode = "radio";
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--reseau":
            exposed = true;
            break;
        case "--port" when i + 1 < args.Length &&
            int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value is > 0 and < 65536:
            port = value;
            i++;
            break;
        case "--station" when i + 1 < args.Length && args[i + 1].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'):
            shortcode = args[++i];
            break;
        default:
            Console.WriteLine(SimulatorText.Usage);
            return 1;
    }
}

// La clé vient de l'environnement, jamais de la ligne de commande (visible dans la liste des processus).
string? key = Environment.GetEnvironmentVariable("AZURACAST_SIM_KEY") is { Length: > 0 } configured ? configured : null;
var station = new SimulatedStation(shortcode, key);
var endpoint = new IPEndPoint(exposed ? IPAddress.Any : IPAddress.Loopback, port);

var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(endpoint, listen => listen.UseHttps()));
WebApplication app;
try
{
    app = builder.Build();
}
catch (InvalidOperationException)
{
    Console.WriteLine(SimulatorText.CertificateError);
    return 1;
}

app.MapGet("/api/nowplaying/{id}", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    string? presented = context.Request.Headers["X-API-Key"].FirstOrDefault();
    var response = station.Respond(id, presented, DateTimeOffset.UtcNow);
    if (response.Hang)
    {
        try { await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted); }
        catch (OperationCanceledException) { }
        return;
    }
    context.Response.StatusCode = response.Status;
    context.Response.ContentType = "application/json; charset=utf-8";
    await context.Response.WriteAsync(response.Body ?? "", context.RequestAborted);
});

try
{
    await app.StartAsync();
}
catch (InvalidOperationException)
{
    Console.WriteLine(SimulatorText.CertificateError);
    return 1;
}
catch (IOException)
{
    Console.WriteLine(string.Format(SimulatorText.BindError, port));
    return 1;
}

await using (app)
{
    Console.WriteLine(string.Format(SimulatorText.Listening, endpoint, shortcode, port));
    if (exposed)
        Console.WriteLine(SimulatorText.Exposed);
    if (key is not null)
        Console.WriteLine(SimulatorText.KeyRequired);
    Console.WriteLine(SimulatorText.Help);
    while (Console.ReadLine() is { } line && SimulatorCommands.Execute(station, line, DateTimeOffset.UtcNow) is { } answer)
        Console.WriteLine(answer);
    await app.StopAsync();
}
return 0;

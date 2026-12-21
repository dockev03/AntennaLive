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
int streamPort = 8000;
string? streamFile = null;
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
        case "--flux-port" when i + 1 < args.Length &&
            int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int fluxPort) && fluxPort is > 0 and < 65536:
            streamPort = fluxPort;
            i++;
            break;
        case "--flux-fichier" when i + 1 < args.Length:
            streamFile = args[++i];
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
string? icecastPassword = Environment.GetEnvironmentVariable("ICECAST_SIM_PASSWORD") is { Length: > 0 } password ? password : null;
var station = new SimulatedStation(shortcode, key, icecastPassword);
station.Stream = new SimulatedStream(StreamTone.Load(streamFile), StreamTone.BitRate / 8);
var endpoint = new IPEndPoint(exposed ? IPAddress.Any : IPAddress.Loopback, port);

var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();
var streamEndpoint = new IPEndPoint(endpoint.Address, streamPort);
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Listen(endpoint, listen => listen.UseHttps());
    kestrel.Listen(streamEndpoint); // Flux public du H24 en HTTP, comme beaucoup de serveurs Icecast.
});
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

app.MapGet("/api/station/{id}/schedule", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    await WriteAsync(context, station.RespondSchedule(id, DateTimeOffset.UtcNow), "application/json; charset=utf-8");
});

app.MapPost("/api/station/{id}/nowplaying/update", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    string? presented = context.Request.Headers["X-API-Key"].FirstOrDefault();
    string? title = null, artist = null;
    if (context.Request.HasFormContentType)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        title = form["title"].FirstOrDefault();
        artist = form["artist"].FirstOrDefault();
    }
    await WriteAsync(context, station.RespondMetadata(id, presented, title, artist), "application/json; charset=utf-8");
});

app.MapGet("/admin/metadata", async context =>
{
    var query = context.Request.Query;
    var response = station.RespondIcecast(query["mount"].FirstOrDefault(), query["mode"].FirstOrDefault(),
        query["song"].FirstOrDefault(), context.Request.Headers.Authorization.FirstOrDefault());
    if (response.Status == 401)
        context.Response.Headers.WWWAuthenticate = "Basic realm=\"Icecast2 Server\"";
    await WriteAsync(context, response, "text/xml; charset=utf-8");
});

app.MapGet("/listen/{id}/radio.mp3", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    if (id != shortcode || !station.Stream.TryOpen(out int session, out var wait))
    {
        context.Response.StatusCode = id == shortcode ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status404NotFound;
        return;
    }
    context.Response.ContentType = "audio/mpeg";
    context.Response.Headers["icy-name"] = shortcode;
    try
    {
        await station.Stream.ServeAsync(context.Response.Body, session, wait, TimeProvider.System, context.RequestAborted);
    }
    catch (Exception error) when (error is OperationCanceledException or IOException)
    {
        // L'auditeur est parti.
    }
    context.Abort(); // Coupure : la connexion se ferme sans fin de réponse propre, comme une panne d'Icecast.
});

app.MapGet("/api/station/{id}/files", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    string? presented = context.Request.Headers["X-API-Key"].FirstOrDefault();
    var query = context.Request.Query;
    int? perPage = int.TryParse(query["per_page"].FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out int size)
        ? size : null;
    int page = int.TryParse(query["page"].FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
        ? number : 1;
    await WriteAsync(context, station.RespondMedia(id, presented, perPage, page), "application/json; charset=utf-8");
});

app.MapPost("/api/station/{id}/files/upload", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    string? presented = context.Request.Headers["X-API-Key"].FirstOrDefault();
    var fields = new Dictionary<string, string>();
    byte[] data = [];
    if (context.Request.HasFormContentType)
    {
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        foreach (var field in form)
            fields[field.Key] = field.Value.ToString();
        if (form.Files.GetFile("file") is { } file)
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, context.RequestAborted);
            data = buffer.ToArray();
        }
    }
    await WriteAsync(context, station.RespondUpload(id, presented, fields, data), "application/json; charset=utf-8");
});

app.MapPut("/api/station/{id}/file/{media}", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    string media = context.Request.RouteValues["media"] as string ?? "";
    string? presented = context.Request.Headers["X-API-Key"].FirstOrDefault();
    using var reader = new StreamReader(context.Request.Body);
    string body = await reader.ReadToEndAsync(context.RequestAborted);
    await WriteAsync(context, station.RespondEdit(id, presented, media, body), "application/json; charset=utf-8");
});

app.MapGet("/api/station/{id}/file/{media}/play", async context =>
{
    string id = context.Request.RouteValues["id"] as string ?? "";
    string media = context.Request.RouteValues["media"] as string ?? "";
    string? presented = context.Request.Headers["X-API-Key"].FirstOrDefault();
    var file = station.RespondFile(id, presented, media);
    context.Response.StatusCode = file.Status;
    context.Response.ContentType = file.ContentType;
    context.Response.ContentLength = file.Body.Length;
    await context.Response.Body.WriteAsync(file.Body, context.RequestAborted);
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
    Console.WriteLine(station.Stream.IsAvailable ? string.Format(SimulatorText.StreamListening, streamEndpoint, shortcode) : SimulatorText.StreamMissing);
    if (exposed)
        Console.WriteLine(SimulatorText.Exposed);
    if (key is not null)
        Console.WriteLine(SimulatorText.KeyRequired);
    if (icecastPassword is not null)
        Console.WriteLine(SimulatorText.IcecastPasswordRequired);
    Console.WriteLine(SimulatorText.Help);
    while (Console.ReadLine() is { } line && SimulatorCommands.Execute(station, line, DateTimeOffset.UtcNow) is { } answer)
        Console.WriteLine(answer);
    await app.StopAsync();
}
return 0;

static async Task WriteAsync(HttpContext context, SimulatedResponse response, string contentType)
{
    if (response.Hang)
    {
        try { await Task.Delay(Timeout.InfiniteTimeSpan, context.RequestAborted); }
        catch (OperationCanceledException) { }
        return;
    }
    context.Response.StatusCode = response.Status;
    context.Response.ContentType = contentType;
    await context.Response.WriteAsync(response.Body ?? "", context.RequestAborted);
}

using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using AntennaLive.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AntennaLive.Remote;

/// <summary>
/// Serveur HTTPS de la télécommande (ANI-10, ADR-76). Il ne connaît que <see cref="IRemoteStudio"/> et
/// <see cref="RemoteAccess"/> : ni moteur audio, ni médiathèque, ni réglages. HTTP en clair n'est jamais servi.
/// </summary>
public sealed class RemoteServer : IAsyncDisposable
{
    /// <summary>Le préfixe <c>__Host-</c> impose au navigateur HTTPS, ce seul hôte et le chemin racine.</summary>
    internal const string CookieName = "__Host-antennalive";
    private static readonly TimeSpan PermanentCookie = TimeSpan.FromDays(400);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private static readonly Dictionary<string, (string Resource, string Type)> Files = new(StringComparer.Ordinal)
    {
        ["/"] = ("index.html", "text/html; charset=utf-8"),
        ["/app.js"] = ("app.js", "text/javascript; charset=utf-8"),
        ["/app.css"] = ("app.css", "text/css; charset=utf-8")
    };

    private sealed record PairBody(string? Code);
    private sealed record CellBody(int Row, int Column, long MediaId);
    private sealed record StateBody(RemoteSnapshotView Studio, RemotePage? Page, string Device);
    private sealed record RemoteSnapshotView(string Station, string Clock, bool Live, bool? MicrophoneOpen, bool Rehearsal,
        RemoteTrack? Current, RemoteTrack? Next, IReadOnlyList<RemoteRow> Upcoming);

    private WebApplication app = null!;
    private readonly IRemoteStudio studio;
    private readonly RemoteAccess access;
    private readonly ILogger logger;
    private readonly Func<HttpContext, IPAddress?> remoteAddress;
    private readonly byte[] texts;

    private RemoteServer(IRemoteStudio studio, RemoteAccess access, ILogger logger, CultureInfo culture,
        Func<HttpContext, IPAddress?> remoteAddress)
    {
        this.studio = studio;
        this.access = access;
        this.logger = logger;
        this.remoteAddress = remoteAddress;
        texts = JsonSerializer.SerializeToUtf8Bytes(RemotePageText.All(culture), Json);
    }

    public int Port { get; private set; }

    /// <summary>Écoute sur toutes les cartes IPv4. Une <see cref="IOException"/> signale un port déjà pris.</summary>
    public static async Task<RemoteServer> StartAsync(int port, X509Certificate2 certificate, IRemoteStudio studio,
        RemoteAccess access, CultureInfo culture, ILogger? logger, CancellationToken token,
        Func<HttpContext, IPAddress?>? remoteAddress = null)
    {
        var server = new RemoteServer(studio, access, logger ?? NullLogger.Instance, culture,
            remoteAddress ?? (static context => context.Connection.RemoteIpAddress));
        (server.app, server.Port) = await KestrelHost.StartAsync(port, certificate, server.HandleAsync, token).ConfigureAwait(false);
        return server;
    }

    public ValueTask DisposeAsync() => KestrelHost.StopAsync(app);

    private async Task HandleAsync(HttpContext context)
    {
        if (!RemoteNetwork.IsLocal(remoteAddress(context)))
        {
            context.Abort();
            return;
        }
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; " +
            "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "no-store";
        headers["Referrer-Policy"] = "no-referrer";
        try
        {
            await RouteAsync(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception error) when (error is JsonException or Microsoft.AspNetCore.Http.BadHttpRequestException)
        {
            Fail(context, StatusCodes.Status400BadRequest);
        }
        catch (Exception error)
        {
            logger.LogWarning("Télécommande : {ErrorType}", error.GetType().Name);
            Fail(context, StatusCodes.Status500InternalServerError);
        }

        static void Fail(HttpContext context, int status)
        {
            if (!context.Response.HasStarted)
                context.Response.StatusCode = status;
        }
    }

    private Task RouteAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? "";
        if (HttpMethods.IsGet(context.Request.Method))
        {
            if (Files.TryGetValue(path, out var file))
                return SendFileAsync(context, file.Resource, file.Type);
            return path switch
            {
                "/texts.json" => SendTextsAsync(context),
                "/api/state" => StateAsync(context),
                _ => Status(context, StatusCodes.Status404NotFound)
            };
        }
        if (!HttpMethods.IsPost(context.Request.Method))
            return Status(context, StatusCodes.Status405MethodNotAllowed);
        // Une autre page ouverte sur la tablette ne doit rien pouvoir commander : l'origine est exigée, et doit être la nôtre.
        if (context.Request.Headers.Origin != $"https://{context.Request.Host.Value}" || !context.Request.HasJsonContentType())
            return Status(context, StatusCodes.Status403Forbidden);
        return path switch
        {
            "/api/pair" => PairAsync(context),
            "/api/press" => CommandAsync(context, start: true),
            "/api/stop" => CommandAsync(context, start: false),
            _ => Status(context, StatusCodes.Status404NotFound)
        };
    }

    private async Task PairAsync(HttpContext context)
    {
        var body = await context.Request.ReadFromJsonAsync<PairBody>(Json, context.RequestAborted).ConfigureAwait(false);
        var result = await access.PairAsync(body?.Code, context.RequestAborted).ConfigureAwait(false);
        if (result.Status != PairingStatus.Paired)
        {
            logger.LogWarning("Télécommande : appairage refusé ({Status})", result.Status);
            context.Response.StatusCode = result.Status == PairingStatus.Locked
                ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized;
            return;
        }
        context.Response.Cookies.Append(CookieName, result.Token!, new CookieOptions
        {
            Secure = true,
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
            MaxAge = result.Expires is null ? PermanentCookie : RemoteAccess.PresenterLifetime
        });
        logger.LogInformation("Télécommande : tablette appairée");
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    private Task StateAsync(HttpContext context)
    {
        if (!Authenticate(context, out var device))
            return Status(context, StatusCodes.Status401Unauthorized);
        var now = studio.Snapshot;
        return context.Response.WriteAsJsonAsync(new StateBody(
            new RemoteSnapshotView(now.Station, now.Clock, now.Live, now.MicrophoneOpen, now.Rehearsal, now.Current, now.Next, now.Upcoming),
            now.Pages.GetValueOrDefault(device.PageId), device.Name), Json, context.RequestAborted);
    }

    private async Task CommandAsync(HttpContext context, bool start)
    {
        if (!Authenticate(context, out var device))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        if (!access.TryTakeCommand(device.Id))
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return;
        }
        var body = await context.Request.ReadFromJsonAsync<CellBody>(Json, context.RequestAborted).ConfigureAwait(false);
        if (body is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        // La page vient de l'accès enregistré, jamais de la requête.
        var result = start
            ? await studio.PressAsync(device.PageId, body.Row, body.Column, body.MediaId, context.RequestAborted).ConfigureAwait(false)
            : await studio.StopAsync(device.PageId, body.Row, body.Column, body.MediaId, context.RequestAborted).ConfigureAwait(false);
        logger.LogInformation("Télécommande {Device} : {Command} case {Row},{Column} : {Result}", device.Name,
            start ? "lancer" : "arrêter", body.Row + 1, body.Column + 1, result);
        await context.Response.WriteAsJsonAsync(new { result }, Json, context.RequestAborted).ConfigureAwait(false);
    }

    private bool Authenticate(HttpContext context, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out RemoteDevice? device) =>
        access.TryAuthenticate(context.Request.Cookies[CookieName], out device);

    private static Task Status(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    private async Task SendTextsAsync(HttpContext context)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.Body.WriteAsync(texts, context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task SendFileAsync(HttpContext context, string name, string type)
    {
        await using var source = typeof(RemoteServer).Assembly.GetManifestResourceStream($"Web/{name}")!;
        context.Response.ContentType = type;
        context.Response.ContentLength = source.Length;
        await source.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
    }
}

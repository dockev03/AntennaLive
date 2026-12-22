using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace AntennaLive.Remote;

/// <summary>
/// Point de santé HTTPS pour Uptime Kuma ou Grafana (INS-14, ADR-83). En lecture seule, derrière un jeton, réservé au réseau
/// local. Il ne connaît que <see cref="HealthBoard"/>. Le contrat est dans <c>docs/INTEGRATIONS.md</c>.
/// </summary>
public sealed class HealthServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private sealed record Overview(HealthStatus Status, HealthState Components);

    private readonly HealthBoard board;
    private readonly Func<string?> tokenHash;
    private readonly Func<HttpContext, IPAddress?> remoteAddress;
    private WebApplication app = null!;

    private HealthServer(HealthBoard board, Func<string?> tokenHash, Func<HttpContext, IPAddress?> remoteAddress)
    {
        this.board = board;
        this.tokenHash = tokenHash;
        this.remoteAddress = remoteAddress;
    }

    public int Port { get; private set; }

    /// <summary>Le jeton est relu à chaque requête : un jeton renouvelé remplace l'ancien sans redémarrage.</summary>
    public static async Task<HealthServer> StartAsync(int port, X509Certificate2 certificate, HealthBoard board,
        Func<string?> tokenHash, CancellationToken token, Func<HttpContext, IPAddress?>? remoteAddress = null)
    {
        var server = new HealthServer(board, tokenHash, remoteAddress ?? (static context => context.Connection.RemoteIpAddress));
        (server.app, server.Port) = await KestrelHost.StartAsync(port, certificate, server.HandleAsync, token).ConfigureAwait(false);
        return server;
    }

    public ValueTask DisposeAsync() => KestrelHost.StopAsync(app);

    private Task HandleAsync(HttpContext context)
    {
        if (!RemoteNetwork.IsLocal(remoteAddress(context)))
        {
            context.Abort();
            return Task.CompletedTask;
        }
        var response = context.Response;
        response.Headers.CacheControl = "no-store";
        response.Headers.XContentTypeOptions = "nosniff";
        if (!HealthToken.Matches(context.Request.Headers.Authorization, tokenHash()))
        {
            response.Headers.WWWAuthenticate = "Bearer";
            response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return Task.CompletedTask;
        }
        var state = board.Read();
        return context.Request.Path.Value switch
        {
            "/health" => Write(context, HealthRules.Overall(state), new Overview(HealthRules.Overall(state), state)),
            "/health/audio" => Write(context, state.Audio.Status, state.Audio),
            "/health/x32" => Write(context, state.X32.Status, state.X32),
            "/health/azuracast" => Write(context, state.AzuraCast.Status, state.AzuraCast),
            _ => NotFound(context)
        };
    }

    private static Task Write<T>(HttpContext context, HealthStatus status, T body)
    {
        context.Response.StatusCode = HealthRules.Fails(status)
            ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
        return context.Response.WriteAsJsonAsync(body, Json, context.RequestAborted);
    }

    private static Task NotFound(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
}

using System.Net;
using System.Text;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Tools.AzuraCast;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>
/// Grille (AZC-05) et titre du direct par l'API AzuraCast ou par Icecast (AZC-04), ADR-38 : clients réels contre le
/// simulateur de tools/, sans réseau.
/// </summary>
public sealed class AzuraCastLiveTests
{
    private static readonly Uri Endpoint = new("https://192.168.1.20");
    private static readonly Uri IcecastEndpoint = new("https://192.168.1.21:8443");
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 21, 30, 0, TimeSpan.Zero);
    private static readonly LiveMetadata Track = new("Titre du direct", "Artiste du direct");

    [Fact]
    public async Task ReadsTheDjSlotOfTheScheduleWithoutKey()
    {
        var station = new SimulatedStation("radio");
        using var client = new AzuraCastHttpClient(_ => new HttpClient(new StationBridge(station), disposeHandler: true));

        var empty = await client.GetScheduleAsync(Endpoint, "radio", null, default);
        Assert.Equal(AzuraCastFetchStatus.Ok, empty.Status);
        Assert.Empty(empty.Entries!);

        Assert.Contains("23:00", SimulatorCommands.Execute(station, "grille 23:00", Now, TimeZoneInfo.Utc));
        var schedule = await client.GetScheduleAsync(Endpoint, "radio", null, default);
        var slot = Assert.Single(schedule.Entries!, entry => entry.IsStreamer);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 21, 30, 0, TimeSpan.Zero), slot.Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 23, 0, 0, TimeSpan.Zero), slot.End);
        Assert.True(slot.IsNow);
        Assert.Contains(schedule.Entries!, entry => entry.Type == "playlist" && entry.Start == slot.End);

        SimulatorCommands.Execute(station, "grille 20:00", Now, TimeZoneInfo.Utc);   // déjà passée : le lendemain
        slot = (await client.GetScheduleAsync(Endpoint, "radio", null, default)).Entries!.Single(entry => entry.IsStreamer);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 20, 0, 0, TimeSpan.Zero), slot.End);

        Assert.Contains("aucun", SimulatorCommands.Execute(station, "grille aucune", Now, TimeZoneInfo.Utc));
        Assert.Empty((await client.GetScheduleAsync(Endpoint, "radio", null, default)).Entries!);
    }

    [Fact]
    public async Task ScheduleAsksEnoughRowsAndMapsFailures()
    {
        var station = new SimulatedStation("radio");
        var bridge = new StationBridge(station);
        using var client = new AzuraCastHttpClient(_ => new HttpClient(bridge, disposeHandler: false));
        await client.GetScheduleAsync(Endpoint, "radio", "cle-test", default);
        Assert.Equal("https://192.168.1.20/api/station/radio/schedule?rows=20", bridge.LastUri);
        Assert.Equal("cle-test", bridge.LastKey);

        Assert.Equal(AzuraCastFetchStatus.NotFound, (await client.GetScheduleAsync(Endpoint, "autre", null, default)).Status);
        SimulatorCommands.Execute(station, "panne json", Now);
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await client.GetScheduleAsync(Endpoint, "radio", null, default)).Status);
        SimulatorCommands.Execute(station, "panne 500", Now);
        Assert.Equal(AzuraCastFetchStatus.ServerError, (await client.GetScheduleAsync(Endpoint, "radio", null, default)).Status);
    }

    [Fact]
    public void ScheduleParserIsTolerant()
    {
        var entries = AzuraCastScheduleParser.Parse("""
            [{"type":"streamer","name":"Soir","start":"2026-12-18T21:00:00+01:00","end":"2026-12-18T23:00:00+01:00"},
             {"type":"streamer","name":"Inversé","start_timestamp":200,"end_timestamp":100},
             {"type":"playlist","name":"Sans fin","start_timestamp":100},
             "texte", 12,
             {"type":"playlist","start_timestamp":1000,"end_timestamp":2000,"is_now":true}]
            """u8.ToArray())!;
        Assert.Equal(2, entries.Count);
        Assert.Equal(new DateTimeOffset(2026, 12, 18, 22, 0, 0, TimeSpan.Zero), entries[0].End);
        Assert.True(entries[0].IsStreamer);
        Assert.False(entries[0].IsNow);
        Assert.Equal("", entries[1].Name);
        Assert.True(entries[1].IsNow);

        Assert.Null(AzuraCastScheduleParser.Parse("{}"u8.ToArray()));
        Assert.Null(AzuraCastScheduleParser.Parse("[{"u8.ToArray()));
        var many = "[" + string.Join(",", Enumerable.Repeat("""{"type":"playlist","start_timestamp":1,"end_timestamp":2}""", 80)) + "]";
        Assert.Equal(AzuraCastScheduleParser.MaxEntries, AzuraCastScheduleParser.Parse(Encoding.UTF8.GetBytes(many))!.Count);
    }

    [Fact]
    public async Task AzuraCastMetadataGoesAsFormWithTheKeyInTheHeaderOnly()
    {
        var station = new SimulatedStation("radio", "cle-test");
        var bridge = new StationBridge(station);
        using var client = new AzuraCastHttpClient(_ => new HttpClient(bridge, disposeHandler: false));

        Assert.Equal(AzuraCastFetchStatus.Ok, await client.UpdateMetadataAsync(Endpoint, "radio", "cle-test", Track, default));
        Assert.Equal("https://192.168.1.20/api/station/radio/nowplaying/update", bridge.LastUri);
        Assert.Equal(HttpMethod.Post, bridge.LastMethod);
        Assert.Equal("cle-test", bridge.LastKey);
        Assert.Contains("Artiste du direct - Titre du direct", SimulatorCommands.Execute(station, "métadonnées", Now));
        Assert.Contains("API AzuraCast", SimulatorCommands.Execute(station, "métadonnées", Now));

        Assert.Equal(AzuraCastFetchStatus.Unauthorized, await client.UpdateMetadataAsync(Endpoint, "radio", "autre", Track, default));
        SimulatorCommands.Execute(station, "panne métadonnées", Now);
        Assert.Equal(AzuraCastFetchStatus.ServerError, await client.UpdateMetadataAsync(Endpoint, "radio", "cle-test", Track, default));
        SimulatorCommands.Execute(station, "reprise", Now);
        Assert.Equal(AzuraCastFetchStatus.Ok, await client.UpdateMetadataAsync(Endpoint, "radio", "cle-test", Track, default));
    }

    [Fact]
    public async Task AzuraCastMetadataWithoutKeyOrTitleSendsNothing()
    {
        int sent = 0;
        using var client = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ =>
        {
            sent++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        })));
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, await client.UpdateMetadataAsync(Endpoint, "radio", "", Track, default));
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse,
            await client.UpdateMetadataAsync(Endpoint, "radio", "cle", new LiveMetadata(" ", null), default));
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse,
            await client.UpdateMetadataAsync(new Uri("https://8.8.8.8"), "radio", "cle", Track, default));
        Assert.Equal(0, sent);
    }

    [Fact]
    public async Task IcecastMetadataUsesBasicAuthAndKeepsThePasswordOutOfTheAddress()
    {
        var station = new SimulatedStation("radio", icecastPassword: "mot-de-passe");
        var bridge = new StationBridge(station);
        using var client = new IcecastMetadataClient(_ => new HttpClient(bridge, disposeHandler: false));

        Assert.Equal(AzuraCastFetchStatus.Ok,
            await client.UpdateAsync(IcecastEndpoint, "/radio.mp3", "source", "mot-de-passe", Track, default));
        Assert.Equal("https://192.168.1.21:8443/admin/metadata?mount=%2Fradio.mp3&mode=updinfo&song=Artiste%20du%20direct%20-%20Titre%20du%20direct&charset=UTF-8",
            bridge.LastUri);
        Assert.DoesNotContain("mot-de-passe", bridge.LastUri);
        Assert.Equal("Basic", bridge.LastAuthorization?.Split(' ')[0]);
        Assert.Contains("Icecast /radio.mp3", SimulatorCommands.Execute(station, "métadonnées", Now));

        Assert.Equal(AzuraCastFetchStatus.Unauthorized,
            await client.UpdateAsync(IcecastEndpoint, "/radio.mp3", "source", "autre", Track, default));
        Assert.Equal(AzuraCastFetchStatus.Unauthorized,
            await client.UpdateAsync(IcecastEndpoint, "/radio.mp3", "invite", "mot-de-passe", Track, default));
    }

    [Theory]
    [InlineData("http://192.168.1.21:8000", "/radio.mp3", "source")]
    [InlineData("https://8.8.8.8", "/radio.mp3", "source")]
    [InlineData("https://192.168.1.21", "radio.mp3", "source")]
    [InlineData("https://192.168.1.21", "/radio mp3", "source")]
    [InlineData("https://192.168.1.21", "/radio.mp3", "sou:rce")]
    [InlineData("https://192.168.1.21", "/radio.mp3", "")]
    public async Task IcecastRefusesPlainHttpPublicAddressOrOddMountAndUser(string address, string mount, string user)
    {
        int sent = 0;
        using var client = new IcecastMetadataClient(_ => new HttpClient(new Fixed(_ =>
        {
            sent++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        })));
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, await client.UpdateAsync(new Uri(address), mount, user, "secret", Track, default));
        Assert.Equal(0, sent);
    }

    [Fact]
    public async Task IcecastNetworkFailureIsAStatus()
    {
        using var client = new IcecastMetadataClient(_ => new HttpClient(new Fixed(_ => throw new HttpRequestException("refusé"))));
        Assert.Equal(AzuraCastFetchStatus.Unreachable,
            await client.UpdateAsync(IcecastEndpoint, "/radio.mp3", "source", "secret", Track, default));
    }

    [Fact]
    public void SimulatorTakesAcceptedTitlesIntoNowPlayingAndHistory()
    {
        var station = new SimulatedStation("radio");
        var now = DateTimeOffset.UnixEpoch.AddDays(1);
        station.RespondMetadata("radio", "cle", "Titre", "Artiste", now);
        station.RespondMetadata("radio", "cle", "Titre", "Artiste", now);   // identique : une seule ligne
        Assert.Equal("Artiste - Titre", Assert.Single(station.History).Text);
        Assert.Contains("\"title\":\"Titre\"", station.Respond("radio", null, now).Body, StringComparison.Ordinal);

        station.HistoryFailure = true;
        Assert.Equal(200, station.RespondMetadata("radio", "cle", "Perdu", "Artiste", now).Status);
        Assert.Single(station.History);
        Assert.DoesNotContain("Perdu", station.Respond("radio", null, now).Body, StringComparison.Ordinal);
    }

    [Fact]
    public void SimulatorServesAFullDaySchedule()
    {
        var station = new SimulatedStation("radio") { FullSchedule = true };
        var body = station.RespondSchedule("radio", DateTimeOffset.UnixEpoch.AddDays(1)).Body!;
        Assert.Equal(4, AzuraCastScheduleParser.Parse(Encoding.UTF8.GetBytes(body))!.Count);
    }

    [Fact]
    public void LiveMetadataIsCleanedAndCut()
    {
        var metadata = new LiveMetadata("  Titre\r\navec\tretour  ", null);
        Assert.Equal("Titreavecretour", metadata.Title);
        Assert.Equal("", metadata.Artist);
        Assert.Equal("Titreavecretour", metadata.Song);
        Assert.Equal(LiveMetadata.MaxText, new LiveMetadata(new string('t', 500), "A").Title.Length);
        Assert.Equal("Artiste", new LiveMetadata("", "Artiste").Song);
        Assert.True(new LiveMetadata(null, " ").IsEmpty);
        Assert.Equal(new LiveMetadata("T", "A"), new LiveMetadata("T ", " A"));
    }

    /// <summary>Relie les clients au simulateur sans socket, route par route, comme le serveur HTTPS de l'outil.</summary>
    private sealed class StationBridge(SimulatedStation station) : HttpMessageHandler
    {
        public string? LastUri { get; private set; }
        public string? LastKey { get; private set; }
        public string? LastAuthorization { get; private set; }
        public HttpMethod? LastMethod { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            LastUri = uri.AbsoluteUri;
            LastMethod = request.Method;
            LastKey = request.Headers.TryGetValues("X-API-Key", out var keys) ? keys.Single() : null;
            LastAuthorization = request.Headers.Authorization?.ToString();
            string[] segments = uri.AbsolutePath.Trim('/').Split('/');
            SimulatedResponse response;
            switch (segments)
            {
                case ["api", "station", var id, "schedule"]:
                    response = station.RespondSchedule(id, Now);
                    break;
                case ["api", "station", var id, "nowplaying", "update"]:
                    var form = Query(await request.Content!.ReadAsStringAsync(cancellationToken));
                    response = station.RespondMetadata(id, LastKey, form.GetValueOrDefault("title"), form.GetValueOrDefault("artist"));
                    break;
                case ["admin", "metadata"]:
                    var query = Query(uri.Query.TrimStart('?'));
                    response = station.RespondIcecast(query.GetValueOrDefault("mount"), query.GetValueOrDefault("mode"),
                        query.GetValueOrDefault("song"), LastAuthorization);
                    break;
                default:
                    response = station.Respond(segments[^1], LastKey, Now);
                    break;
            }
            if (response.Hang)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage((HttpStatusCode)response.Status)
            {
                Content = new StringContent(response.Body ?? "", Encoding.UTF8, "application/json")
            };
        }

        private static Dictionary<string, string> Query(string text) =>
            text.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(pair => pair.Split('=', 2))
                .ToDictionary(pair => Uri.UnescapeDataString(pair[0]),
                    pair => pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "");
    }

    private sealed class Fixed(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}

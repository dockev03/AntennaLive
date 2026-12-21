using System.Net;
using System.Text;
using AntennaLive.Integrations.AzuraCast;
using AntennaLive.Tools.AzuraCast;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Médiathèque AzuraCast (AZC-03) : liste paginée, cues et téléchargement, contre le simulateur de tools/ sans réseau.</summary>
public sealed class AzuraCastMediaTests
{
    private static readonly Uri Endpoint = new("https://192.168.1.20");

    [Fact]
    public async Task ReadsEveryPageWithTheKeyInTheHeaderOnly()
    {
        var station = new SimulatedStation("radio", "cle-media");
        SimulatorCommands.Execute(station, "médias 1200", DateTimeOffset.UnixEpoch);
        using var client = Create(station, out var bridge);

        var first = await client.GetMediaPageAsync(Endpoint, "radio", "cle-media", 1, default);
        Assert.Equal(AzuraCastFetchStatus.Ok, first.Status);
        Assert.Equal(3, first.TotalPages);
        Assert.Equal(AzuraCastHttpClient.MediaPageSize, first.Items!.Count);
        var last = await client.GetMediaPageAsync(Endpoint, "radio", "cle-media", 3, default);
        Assert.Equal(200, last.Items!.Count);
        Assert.Equal("https://192.168.1.20/api/station/radio/files?per_page=500&page=3", bridge.LastUri);
        Assert.Equal("cle-media", bridge.LastKey);
        Assert.DoesNotContain("cle-media", bridge.LastUri);
    }

    [Fact]
    public async Task ReadsTagsAndCuesAsAzuraCastGivesThem()
    {
        var station = new SimulatedStation("radio");
        using var client = Create(station, out _);
        var items = (await client.GetMediaPageAsync(Endpoint, "radio", "cle", 1, default)).Items!;

        var first = items[0];
        Assert.Equal(1, first.RemoteId);
        Assert.Equal("sim00000001", first.UniqueId);
        Assert.Equal("Musique/Artiste 1/Artiste 1 - Titre 1.wav", first.Path);
        Assert.Equal(("Titre 1", "Artiste 1", "Album simulé", "Pop"), (first.Title, first.Artist, first.Album, first.Genre));
        Assert.Equal(TimeSpan.FromSeconds(35), first.Length);
        Assert.Equal(new AzuraCastCues(TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(33), TimeSpan.FromSeconds(3),
            TimeSpan.FromSeconds(30)), first.Cues);
        Assert.Equal(default, items[1].Cues);
    }

    [Theory]
    [InlineData("", AzuraCastFetchStatus.Unauthorized)]
    [InlineData("panne médias", AzuraCastFetchStatus.ServerError)]
    public async Task RefusedKeyAndOutageAreStatuses(string command, AzuraCastFetchStatus expected)
    {
        var station = new SimulatedStation("radio");
        SimulatorCommands.Execute(station, command, DateTimeOffset.UnixEpoch);
        using var client = Create(station, out _);
        string? key = command.Length == 0 ? null : "cle";
        Assert.Equal(expected, (await client.GetMediaPageAsync(Endpoint, "radio", key, 1, default)).Status);
        using var file = new MemoryStream();
        Assert.Equal(expected, await client.DownloadMediaAsync(Endpoint, "radio", key, 1, file, 1 << 20, default));
    }

    [Fact]
    public async Task DownloadCopiesTheWholeFileAndStopsAtTheCeiling()
    {
        var station = new SimulatedStation("radio");
        using var client = Create(station, out var bridge);
        using var file = new MemoryStream();

        Assert.Equal(AzuraCastFetchStatus.Ok, await client.DownloadMediaAsync(Endpoint, "radio", "cle", 1, file, 1 << 20, default));
        Assert.Equal(SimulatedStation.SilentWave(35), file.ToArray());
        Assert.Equal("https://192.168.1.20/api/station/radio/file/1/play", bridge.LastUri);

        using var small = new MemoryStream();
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, await client.DownloadMediaAsync(Endpoint, "radio", "cle", 1, small, 1000, default));
        Assert.Equal(AzuraCastFetchStatus.NotFound, await client.DownloadMediaAsync(Endpoint, "radio", "cle", 999, small, 1 << 20, default));
    }

    [Fact]
    public async Task ADownloadWithoutAnnouncedLengthStillStopsAtTheCeiling()
    {
        using var client = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Unsized(new byte[5000])) })));
        using var file = new MemoryStream();
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, await client.DownloadMediaAsync(Endpoint, "radio", null, 1, file, 4096, default));
        Assert.True(file.Length <= 4096 + 64 * 1024);
    }

    [Fact]
    public async Task PublicAddressOrOddStationRequestsNothing()
    {
        int sent = 0;
        using var client = new AzuraCastHttpClient(_ => new HttpClient(new Fixed(_ =>
        {
            sent++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        })));
        using var file = new MemoryStream();
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await client.GetMediaPageAsync(new Uri("https://8.8.8.8"), "radio", null, 1, default)).Status);
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await client.GetMediaPageAsync(Endpoint, "../x", null, 1, default)).Status);
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, (await client.GetMediaPageAsync(Endpoint, "radio", null, 0, default)).Status);
        Assert.Equal(AzuraCastFetchStatus.InvalidResponse, await client.DownloadMediaAsync(Endpoint, "radio", null, 0, file, 10, default));
        Assert.Equal(0, sent);
    }

    [Fact]
    public void ParserAcceptsAPlainArrayAndAPaginatedObject()
    {
        var array = AzuraCastMediaParser.Parse("""[{"id":4,"path":"a.mp3","title":"A"}]"""u8.ToArray())!;
        Assert.Equal(1, array.TotalPages);
        Assert.Equal("4", Assert.Single(array.Items!).UniqueId);

        var paged = AzuraCastMediaParser.Parse("""{"total_pages":9999,"rows":[{"id":5,"unique_id":"u5","path":"b.mp3"}]}"""u8.ToArray())!;
        Assert.Equal(AzuraCastMediaParser.MaxPages, paged.TotalPages);
        Assert.Equal("b", Assert.Single(paged.Items!).Title); // Sans titre ni texte : le nom du fichier.
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("\"texte\"")]
    [InlineData("[{\"id\":")]
    [InlineData("{\"rows\":3}")]
    public void ParserRejectsOtherRoots(string json) => Assert.Null(AzuraCastMediaParser.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void ParserSkipsItemsWithoutIdOrPathAndReadsOldOrTextCues()
    {
        var items = AzuraCastMediaParser.Parse("""
            [{"path":"sans-id.mp3"},{"id":2},{"id":-3,"path":"x.mp3"},
             {"id":6,"path":"c.mp3","text":"Artiste - Texte","length":"long",
              "extra_metadata":{"liq_cue_in":"0:02.5","cue_out":"3:10","fade_out":-1,"cross_start_next":"bof","liq_amplify":-2}}]
            """u8.ToArray())!.Items!;
        var item = Assert.Single(items);
        Assert.Equal("Artiste - Texte", item.Title);
        Assert.Null(item.Length);
        Assert.Equal(new AzuraCastCues(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(190)), item.Cues);
    }

    [Fact]
    public void SimulatorCommandsChangeTheLibrary()
    {
        var station = new SimulatedStation("radio");
        Assert.Equal(6, station.MediaCount);
        SimulatorCommands.Execute(station, "médias 3", DateTimeOffset.UnixEpoch);
        SimulatorCommands.Execute(station, "médias retirer 1", DateTimeOffset.UnixEpoch);
        Assert.Equal(2, station.MediaCount);
        SimulatorCommands.Execute(station, "panne médias", DateTimeOffset.UnixEpoch);
        Assert.True(station.MediaFailure);
        SimulatorCommands.Execute(station, "reprise", DateTimeOffset.UnixEpoch);
        Assert.False(station.MediaFailure);
    }

    private static AzuraCastHttpClient Create(SimulatedStation station, out MediaBridge bridge)
    {
        var handler = bridge = new MediaBridge(station);
        return new AzuraCastHttpClient(_ => new HttpClient(handler, disposeHandler: false));
    }

    [Fact]
    public async Task AFileSentInChunksIsCreatedOnTheLastOneThenRetagged()
    {
        var station = new SimulatedStation("radio", "cle-media");
        using var client = Create(station, out var bridge);
        byte[] content = SimulatedStation.SilentWave(400);
        const int Size = 1024 * 1024;
        int total = (content.Length + Size - 1) / Size;
        Assert.True(total > 1);

        for (int number = 1; number <= total; number++)
        {
            Assert.Equal(6, station.MediaCount);
            var data = content.AsMemory((number - 1) * Size, Math.Min(Size, content.Length - (number - 1) * Size));
            var chunk = new AzuraCastUploadChunk("essai", "antennalive", "a_-_b.wav", number, total, Size, content.Length, data);
            Assert.Equal(AzuraCastUploadStatus.Ok, await client.UploadChunkAsync(Endpoint, "radio", "cle-media", chunk, default));
        }
        Assert.Equal("https://192.168.1.20/api/station/radio/files/upload", bridge.LastUri);
        Assert.Equal("cle-media", bridge.LastKey);

        var tags = new AzuraCastTags("Été", "Zoé", "Album", null);
        Assert.Equal(AzuraCastFetchStatus.Ok,
            await client.UpdateMediaTagsAsync(Endpoint, "radio", "cle-media", 7, tags, default));
        var sent = (await client.GetMediaPageAsync(Endpoint, "radio", "cle-media", 1, default)).Items!.Last();
        Assert.Equal(("antennalive/a_-_b.wav", "Été", "Zoé", "Album", "Pop"),
            (sent.Path, sent.Title, sent.Artist, sent.Album, sent.Genre));
        Assert.Equal(TimeSpan.FromSeconds(400), sent.Length);
    }

    [Theory]
    [InlineData("panne envoi", AzuraCastUploadStatus.ServerError)]
    [InlineData("stockage plein", AzuraCastUploadStatus.ServerError)]
    [InlineData("fichier illisible", AzuraCastUploadStatus.Rejected)]
    [InlineData("", AzuraCastUploadStatus.Unauthorized)]
    public async Task UploadFailuresAreStatuses(string command, AzuraCastUploadStatus expected)
    {
        var station = new SimulatedStation("radio", "cle-media");
        SimulatorCommands.Execute(station, command, DateTimeOffset.UnixEpoch);
        using var client = Create(station, out _);
        var chunk = new AzuraCastUploadChunk("essai", "antennalive", "a.wav", 1, 1, 1024, 3, new byte[] { 1, 2, 3 });
        string key = command.Length == 0 ? "autre" : "cle-media";

        Assert.Equal(expected, await client.UploadChunkAsync(Endpoint, "radio", key, chunk, default));
        Assert.Equal(6, station.MediaCount);
    }

    /// <summary>Relie le client au simulateur sans socket, comme les routes du serveur HTTPS de l'outil.</summary>
    private sealed class MediaBridge(SimulatedStation station) : HttpMessageHandler
    {
        public string? LastUri { get; private set; }
        public string? LastKey { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            LastUri = uri.AbsoluteUri;
            LastKey = request.Headers.TryGetValues("X-API-Key", out var keys) ? keys.Single() : null;
            string[] segments = uri.AbsolutePath.Trim('/').Split('/');
            if (segments is ["api", "station", var id, "file", var media, "play"])
            {
                var file = station.RespondFile(id, LastKey, media);
                return new HttpResponseMessage((HttpStatusCode)file.Status) { Content = new ByteArrayContent(file.Body) };
            }
            if (segments is ["api", "station", var station_, "files", "upload"])
            {
                var fields = new Dictionary<string, string>();
                byte[] data = [];
                foreach (var part in (MultipartFormDataContent)request.Content!)
                {
                    string name = part.Headers.ContentDisposition!.Name!.Trim('"');
                    if (name == "file")
                        data = await part.ReadAsByteArrayAsync(cancellationToken);
                    else
                        fields[name] = await part.ReadAsStringAsync(cancellationToken);
                }
                return Json(station.RespondUpload(station_, LastKey, fields, data));
            }
            if (request.Method == HttpMethod.Put && segments is ["api", "station", var owner, "file", var edited])
                return Json(station.RespondEdit(owner, LastKey, edited, await request.Content!.ReadAsStringAsync(cancellationToken)));
            var query = uri.Query.TrimStart('?').Split('&').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
            var response = station.RespondMedia(segments[2], LastKey, int.Parse(query["per_page"]), int.Parse(query["page"]));
            return Json(response);
        }

        private static HttpResponseMessage Json(SimulatedResponse response)
        {
            var message = new HttpResponseMessage((HttpStatusCode)response.Status);
            if (response.Status != 204)
                message.Content = new StringContent(response.Body ?? "", Encoding.UTF8, "application/json");
            return message;
        }
    }

    // Sans longueur connue : StreamContent n'annonce rien pour un flux qui ne se positionne pas.
    private sealed class Unsized(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    private sealed class Fixed(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}

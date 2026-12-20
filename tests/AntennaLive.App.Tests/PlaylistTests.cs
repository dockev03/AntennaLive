using System.Text;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Library;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Import des playlists M3U, M3U8 et PLS (MED-28).</summary>
public sealed class PlaylistTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    // Les chemins absolus prennent la lettre de lecteur sous Windows : on compare des chemins complets.
    private static string[] Full(params string[] paths) => [.. paths.Select(Path.GetFullPath)];

    [Fact]
    public void M3uKeepsOrderResolvesRelativePathsAndIgnoresNetworkAddresses()
    {
        var content = PlaylistParser.Parse(
            "#EXTM3U\r\n#EXTINF:215,Artiste - Un\r\nmusic/un.mp3\r\n\r\n# commentaire\r\n/abs/deux.mp3\r\nhttp://radio.example/stream\r\n..\\autre\\trois.flac\r\n",
            isPls: false, "/studio/playlists");

        Assert.Equal(Full("/studio/playlists/music/un.mp3", "/abs/deux.mp3", "/studio/autre/trois.flac"),
            content.Entries.Select(entry => entry.Path));
        Assert.Equal("Artiste - Un", content.Entries[0].Title);
        Assert.Null(content.Entries[1].Title);
        Assert.Equal(["http://radio.example/stream"], content.Ignored);
    }

    [Fact]
    public void PlsIsOrderedByIndexAndPairsTitles()
    {
        var content = PlaylistParser.Parse(
            "[playlist]\nNumberOfEntries=2\nFile2=/b.mp3\nTitle2=Deux\nFile1=/a.mp3\nLength1=-1\nVersion=2\n", isPls: true, "/x");

        Assert.Equal(Full("/a.mp3", "/b.mp3"), content.Entries.Select(entry => entry.Path));
        Assert.Equal([null, "Deux"], content.Entries.Select(entry => entry.Title));
    }

    [Fact]
    public void FileUrlsBecomeLocalPaths()
    {
        var content = PlaylistParser.Parse("file:///studio/un.mp3\n", false, "/x");

        Assert.Equal(Path.GetFullPath("/studio/un.mp3"), Assert.Single(content.Entries).Path);
    }

    [Theory]
    [InlineData("a.m3u", true)]
    [InlineData("a.M3U8", true)]
    [InlineData("a.pls", true)]
    [InlineData("a.mp3", false)]
    public void SupportedExtensions(string name, bool expected) => Assert.Equal(expected, PlaylistParser.IsSupported(name));

    [Fact]
    public void DecodeFallsBackToWindows1252ButKeepsUtf8()
    {
        var latin = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes("Été.mp3");

        Assert.Equal("Été.mp3", PlaylistLoader.Decode(latin, "a.m3u"));
        Assert.Equal("Été.mp3", PlaylistLoader.Decode(Encoding.UTF8.GetBytes("Été.mp3"), "a.m3u"));
        Assert.Equal("Été.mp3", PlaylistLoader.Decode(Encoding.UTF8.GetBytes("Été.mp3"), "a.m3u8"));
    }

    [Fact]
    public async Task ListFilesReportsMissingUnsupportedAndRemoteEntriesWithoutFailing()
    {
        string known = Touch("un.mp3");
        string playlist = Path.Combine(directory.FullName, "liste.m3u");
        await File.WriteAllTextAsync(playlist, "un.mp3\nabsent.mp3\nnotes.txt\nhttp://x/y\nun.mp3\n");
        var loader = await LoaderAsync();

        var listed = await loader.ListFilesAsync(playlist, default);

        Assert.Equal([known, known], listed.Files);
        Assert.Equal(new[] { PlaylistFinding.Remote, PlaylistFinding.Missing, PlaylistFinding.Unsupported }.Order(),
            listed.Issues.Select(issue => issue.Finding).Order());
    }

    [Fact]
    public async Task ResolveKeepsPlaylistOrderAndRepeatedTracks()
    {
        string one = Touch("un.mp3"), two = Touch("deux.mp3");
        string playlist = Path.Combine(directory.FullName, "liste.pls");
        await File.WriteAllTextAsync(playlist, "[playlist]\nFile1=deux.mp3\nFile2=un.mp3\nFile3=deux.mp3\nFile4=absent.mp3\n");
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([Item("Un", one), Item("Deux", two)], default);
        var loader = new PlaylistLoader(new ExplorerMediaDrop(media, new MediaImporter(media)));

        var tracks = await loader.ResolveAsync(playlist, default);

        Assert.Equal(["Deux", "Un", "Deux"], tracks.Items.Select(item => item.Title));
        Assert.Equal(PlaylistFinding.Missing, Assert.Single(tracks.Issues).Finding);
    }

    private async Task<PlaylistLoader> LoaderAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        return new PlaylistLoader(new ExplorerMediaDrop(media, new MediaImporter(media)));
    }

    private static MediaItem Item(string title, string path) =>
        new(0, path, title, "Artiste", null, null, null, TimeSpan.FromSeconds(60).Ticks, null);

    private string Touch(string name)
    {
        string path = Path.Combine(directory.FullName, name);
        File.WriteAllBytes(path, [0]);
        return path;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(recursive: true);
    }
}

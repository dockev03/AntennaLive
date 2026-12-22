using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Integrations.OnAirDesk;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class OnAirDeskCatalogTests
{
    private static readonly MediaItem Title = new(42, @"X:\Studio\track.wav", "Été indien", "Joe Dassin", null, 1975,
        null, TimeSpan.FromSeconds(200).Ticks, null)
    { Tags = ["FR"], Comment = "Note privée" };

    [Theory]
    [InlineData(183, 15, 180_000, 12_000L)]
    [InlineData(null, 15, 187_000, 12_000L)]
    [InlineData(10, 15, 7_000, null)]
    [InlineData(183, null, 180_000, null)]
    public void ExportsOnlyMetadataWithTimingRelativeToCueIn(int? segue, int? introEnd, long durationMs,
        long? introMs)
    {
        var item = Title with
        {
            Markers = new(CueIn: TimeSpan.FromSeconds(3), IntroEnd: Seconds(introEnd),
                Segue: Seconds(segue), CueOut: TimeSpan.FromSeconds(190))
        };
        using var document = JsonDocument.Parse(OnAirDeskCatalog.Encode([item], default));
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        var track = Assert.Single(root.GetProperty("tracks").EnumerateArray());
        Assert.Equal(["mediaId", "title", "artist", "year", "durationMs", "introMs", "tags"],
            track.EnumerateObject().Select(property => property.Name));
        Assert.Equal("42", track.GetProperty("mediaId").GetString());
        Assert.Equal("Été indien", track.GetProperty("title").GetString());
        Assert.Equal(1975, track.GetProperty("year").GetInt32());
        Assert.Equal(durationMs, track.GetProperty("durationMs").GetInt64());
        var intro = track.GetProperty("introMs");
        Assert.Equal(introMs, intro.ValueKind == JsonValueKind.Null ? null : intro.GetInt64());
        Assert.Equal("FR", Assert.Single(track.GetProperty("tags").EnumerateArray()).GetString());
    }

    [Fact]
    public void VersionTwoCarriesTheNoteOrNullOnEveryTitle()
    {
        var notes = new Dictionary<long, string> { [42] = "Fin en fondu.\nPas de parole sur le refrain." };
        using var document = JsonDocument.Parse(OnAirDeskCatalog.Encode([Title, Title with { Id = 43 }], default, notes));
        Assert.Equal(2, document.RootElement.GetProperty("version").GetInt32());
        var tracks = document.RootElement.GetProperty("tracks").EnumerateArray().ToArray();
        Assert.Equal(notes[42], tracks[0].GetProperty("note").GetString());
        Assert.Equal(JsonValueKind.Null, tracks[1].GetProperty("note").ValueKind);
        var tooLong = new Dictionary<long, string> { [42] = new('n', 4001) };
        Assert.Throws<InvalidDataException>(() => OnAirDeskCatalog.Encode([Title], default, tooLong));
    }

    [Fact]
    public void BoundsTheCompleteSnapshotByTitleCountAndUtf8Bytes()
    {
        var typical = Enumerable.Range(1, OnAirDeskCatalog.MaxTracks).Select(id =>
            Title with { Id = id, Title = $"La chanson de l’été, version de diffusion {id}", Tags = ["FR", "Soul", "1970s"] })
            .ToArray();
        Assert.InRange(OnAirDeskCatalog.Encode(typical, default).Length, 1, OnAirDeskCatalog.MaxBytes);
        var overCount = typical.Append(Title with { Id = OnAirDeskCatalog.MaxTracks + 1 }).ToArray();
        Assert.Throws<InvalidDataException>(() => OnAirDeskCatalog.Encode(overCount, default));
        var longName = new string('é', 500);
        var overBytes = typical.Select(track => track with { Title = longName, Artist = longName }).ToArray();
        Assert.Throws<InvalidDataException>(() => OnAirDeskCatalog.Encode(overBytes, default));
    }

    private static TimeSpan? Seconds(int? value) => value is { } seconds ? TimeSpan.FromSeconds(seconds) : null;
}

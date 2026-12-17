using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Playlist de secours : la catégorie « Secours » et ses sous-catégories (ANI-03).</summary>
public sealed class BackupPlaylistSourceTests
{
    private static MediaItem Item(long id, long? category) =>
        new(id, $"{id}.wav", $"T{id}", null, null, null, null, TimeSpan.FromMinutes(3).Ticks, category);

    [Fact]
    public void SelectsTheBackupCategoryItsChildrenAndNothingElse()
    {
        var categories = new[]
        {
            new Category(1, null, "Musique", "#111111"),
            new Category(2, null, " secours ", "#222222"),
            new Category(3, 2, "Jingles de secours", "#333333"),
            new Category(4, 3, "Petit-fils", "#444444"),
            new Category(5, 1, "Rock", "#555555")
        };
        var tracks = BackupPlaylistSource.Select(categories,
            [Item(10, 1), Item(11, 2), Item(12, 3), Item(13, 4), Item(14, 5), Item(15, null)]);

        Assert.Equal(["T11", "T12", "T13"], tracks.Select(t => t.Title));
        Assert.Equal("#333333", tracks[1].CategoryColor);
    }

    [Fact]
    public void NoBackupCategoryGivesAnEmptyList()
    {
        var tracks = BackupPlaylistSource.Select([new Category(1, null, "Musique", null)], [Item(1, 1)]);
        Assert.Empty(tracks);
    }
}

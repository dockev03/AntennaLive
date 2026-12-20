using AntennaLive.Core;
using AntennaLive.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Fenêtre Doublons et versions (MED-23, MED-27) : signaler, écarter, regrouper.</summary>
public sealed class DuplicatesViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private static MediaItem Item(int index, string title, string artist) =>
        new(0, $"C:\\musique\\{index}.wav", title, artist, null, null, null, TimeSpan.FromMinutes(3).Ticks, null);

    [Fact]
    public async Task ADuplicateGroupIsListedThenDismissedAndVersionsAreGrouped()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([Item(1, "Titre", "Artiste"), Item(2, "TITRE", "artiste"),
            Item(3, "Titre (Radio Edit)", "Artiste")], default);
        var model = new DuplicatesViewModel(media, new MediaVersionRepository(database));

        await model.LoadAsync();
        var group = Assert.Single(model.Groups);
        Assert.Equal(2, group.Members.Count);
        Assert.Equal(DuplicatesText.ReasonMetadata, group.Header);

        await model.ConfirmAsync(group);
        Assert.Empty(model.Groups);
        Assert.Equal(DuplicatesText.NotDuplicateSaved, model.Status);

        model.ShowVersions = true;
        await model.Refresh;
        var suggestion = Assert.Single(model.Groups);
        Assert.Equal(3, suggestion.Ids.Count);

        await model.ConfirmAsync(suggestion);
        Assert.Empty(model.Groups);
        Assert.All(await media.ListAsync(default), item => Assert.NotNull(item.WorkId));
        model.Close();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

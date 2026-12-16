using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class CartridgePickerViewModelTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<CartridgePickerViewModel> OpenAsync(int tracks = 3)
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var media = new MediaRepository(database);
        var categories = new CategoryRepository(database);
        long chronicles = await categories.AddAsync("Rubrique test", null, "#52E1BE", default);
        var items = new List<AntennaLive.Core.MediaItem>
        {
            new(0, "C:\\a.wav", "Interview du maire", "Radio", null, 2024, null, TimeSpan.FromSeconds(90).Ticks, chronicles),
            new(0, "C:\\b.wav", "Jingle matin", null, null, null, null, TimeSpan.FromSeconds(8).Ticks, null),
            new(0, "C:\\c.wav", "Météo", "Studio", null, 2023, null, TimeSpan.FromSeconds(30).Ticks, chronicles)
        };
        for (int i = 3; i < tracks; i++)
            items.Add(new(0, $"C:\\t{i}.wav", $"Titre {i}", null, null, null, null, TimeSpan.FromSeconds(10).Ticks, null));
        await media.SaveBatchAsync(items, default);
        var model = new CartridgePickerViewModel(media, categories);
        await model.LoadAsync();
        return model;
    }

    [Fact]
    public async Task WithoutSearchEveryTrackIsListedByTitleAndTheFirstIsSelected()
    {
        var model = await OpenAsync();
        Assert.Equal(["Interview du maire", "Jingle matin", "Météo"], model.Results.Select(r => r.Track.Title));
        Assert.Same(model.Results[0], model.Selected);
        Assert.Equal("1:30", model.Results[0].Duration);
    }

    [Fact]
    public async Task TheSearchUsesTheLibraryRuleOnTitleCategoryAndYear()
    {
        var model = await OpenAsync();
        model.Search = "rubrique";
        await model.SearchTask;
        Assert.Equal(["Interview du maire", "Météo"], model.Results.Select(r => r.Track.Title));

        model.Search = "meteo 2023";
        await model.SearchTask;
        Assert.Equal("Météo", Assert.Single(model.Results).Track.Title);

        model.Search = "zzz";
        await model.SearchTask;
        Assert.Empty(model.Results);
        Assert.Equal(CartridgeText.NoResult, model.Note);
        Assert.Null(model.Selected);
    }

    [Fact]
    public async Task ResultsAreCappedAndTheUserIsToldToRefine()
    {
        var model = await OpenAsync(tracks: CartridgePickerViewModel.MaxResults + 20);
        Assert.Equal(CartridgePickerViewModel.MaxResults, model.Results.Count);
        Assert.Equal(string.Format(CartridgeText.MoreResults, CartridgePickerViewModel.MaxResults), model.Note);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        directory.Delete(true);
    }
}

using System.Text.Json;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Integrations.OnAirDesk;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class OnAirDeskCatalogSyncTests
{
    [Fact]
    public async Task PublishesOnlyWhenEnabledAndRefreshesTheLastCompleteSnapshot()
    {
        await using var studio = new FaderStudio();
        await studio.Database.InitializeAsync(default);
        var preferences = new IntegrationPreferences(studio.Settings, new SecretProtector());
        var media = new MediaRepository(studio.Database);
        var time = new ManualTime();
        var desk = new OnAirDeskSimulator();
        using var sync = new OnAirDeskCatalogSync(media, new MediaNoteRepository(studio.Database), preferences, desk, time,
            NullLogger<OnAirDeskCatalogSync>.Instance);
        const string endpoint = "https://desk.studio";

        Assert.True(await preferences.SaveAsync(false, true, endpoint, "test-token", default));
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.Off, sync.Status);
        Assert.Equal(0, desk.CatalogSends);

        Assert.True(await preferences.SaveAsync(false, true, endpoint, "", null, default, publishCatalog: true));
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.Published, sync.Status);
        Assert.Equal(1, desk.CatalogSends);
        using (var empty = JsonDocument.Parse(desk.Catalog!))
            Assert.Empty(empty.RootElement.GetProperty("tracks").EnumerateArray());

        await media.SaveBatchAsync([new MediaItem(0, studio.WriteWave(30), "Été indien", null, null, 1975, null,
            TimeSpan.FromSeconds(30).Ticks, null)], default);
        var title = Assert.Single(await media.ListAsync(default));
        await media.SaveTagsAsync(title.Id, ["FR"], default);
        desk.Online = false;
        time.Advance(60);
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.Offline, sync.Status);
        Assert.Equal(1, desk.CatalogSends);

        await media.SaveTagsAsync(title.Id, ["FR", "Soul"], default);
        desk.Online = true;
        time.Advance(60);
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.Published, sync.Status);
        Assert.Equal(2, desk.CatalogSends);
        using (var catalog = JsonDocument.Parse(desk.Catalog!))
        {
            var received = Assert.Single(catalog.RootElement.GetProperty("tracks").EnumerateArray());
            Assert.Equal("Été indien", received.GetProperty("title").GetString());
            Assert.Equal(["FR", "Soul"], received.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()));
        }

        time.Advance(299);
        await sync.SynchronizeAsync(default);
        Assert.Equal(2, desk.CatalogSends);
        time.Advance(1);
        await sync.SynchronizeAsync(default);
        Assert.Equal(3, desk.CatalogSends);

        // Notes partagées (OAD-14) : à la demande seulement, et selon la version annoncée.
        var notes = new MediaNoteRepository(studio.Database);
        Assert.True(await notes.SaveAsync(title.Id, "Fin en fondu", default));
        time.Advance(60);
        await sync.SynchronizeAsync(default);
        Assert.Equal(3, desk.CatalogSends);
        Assert.True(await preferences.SaveAsync(false, true, endpoint, "", null, default, shareNotes: true));
        desk.CatalogVersion = 1;
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.PublishedWithoutNotes, sync.Status);
        Assert.Equal(4, desk.CatalogSends);
        using (var older = JsonDocument.Parse(desk.Catalog!))
            Assert.Equal(1, older.RootElement.GetProperty("version").GetInt32());

        desk.CatalogVersion = 2;
        time.Advance(60);
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.Published, sync.Status);
        using (var shared = JsonDocument.Parse(desk.Catalog!))
            Assert.Equal("Fin en fondu",
                Assert.Single(shared.RootElement.GetProperty("tracks").EnumerateArray()).GetProperty("note").GetString());

        Assert.True(await notes.SaveAsync(title.Id, "", default));
        time.Advance(60);
        await sync.SynchronizeAsync(default);
        Assert.Equal(6, desk.CatalogSends);
        using (var cleared = JsonDocument.Parse(desk.Catalog!))
            Assert.Equal(JsonValueKind.Null,
                Assert.Single(cleared.RootElement.GetProperty("tracks").EnumerateArray()).GetProperty("note").ValueKind);

        var lastCatalog = desk.Catalog;
        await media.SaveTagsAsync(title.Id, [new string('x', 101)], default);
        time.Advance(60);
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.OutOfBounds, sync.Status);
        Assert.Same(lastCatalog, desk.Catalog);

        Assert.True(await preferences.SaveAsync(false, true, endpoint, "", null, default, publishCatalog: false));
        await sync.SynchronizeAsync(default);
        Assert.Equal(OnAirDeskCatalogStatus.Off, sync.Status);
        Assert.Equal(6, desk.CatalogSends);
        var reloaded = new IntegrationPreferences(studio.Settings, new SecretProtector());
        await reloaded.LoadAsync(default);
        Assert.True(reloaded.Current.ShareOnAirDeskNotes);
    }
}

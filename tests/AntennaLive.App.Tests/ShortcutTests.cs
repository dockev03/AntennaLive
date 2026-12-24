using System.Windows.Input;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class ShortcutTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();

    private async Task<(SettingRepository Settings, ShortcutPreferences Preferences)> OpenAsync()
    {
        var database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        await database.InitializeAsync(default);
        var settings = new SettingRepository(database);
        return (settings, new ShortcutPreferences(settings));
    }

    [Theory]
    [InlineData("F13", Key.F13, ModifierKeys.None)]
    [InlineData("Ctrl+Shift+F5", Key.F5, ModifierKeys.Control | ModifierKeys.Shift)]
    [InlineData("Ctrl+Alt+Shift+A", Key.A, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift)]
    public void ChordTextRoundTrips(string text, Key key, ModifierKeys modifiers)
    {
        Assert.True(ShortcutChord.TryParse(text, out var chord));
        Assert.Equal(new ShortcutChord(key, modifiers), chord);
        Assert.Equal(text, chord.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Banane")]
    [InlineData("Win+F5")]
    [InlineData("Shift+Ctrl+F5")]
    [InlineData("Ctrl+Ctrl+F5")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+LeftShift")]
    [InlineData("5")]
    public void IllFormedChordsAreRefused(string text) => Assert.False(ShortcutChord.TryParse(text, out _));

    [Fact]
    public void FullscreenCancelAndCloseKeysAreReserved()
    {
        var map = new ShortcutMap();
        Assert.Equal(ShortcutAssign.Reserved, map.TryAssign(ShortcutCatalog.RundownStart, new(Key.F11, ModifierKeys.None), out _));
        Assert.Equal(ShortcutAssign.Reserved, map.TryAssign(ShortcutCatalog.RundownStart, new(Key.Escape, ModifierKeys.None), out _));
        Assert.Equal(ShortcutAssign.Reserved, map.TryAssign(ShortcutCatalog.RundownStart, new(Key.F4, ModifierKeys.Alt), out _));
        Assert.Equal(new ShortcutChord(Key.F5, ModifierKeys.None), map.ChordOf(ShortcutCatalog.RundownStart));
    }

    [Fact]
    public void ATouchServesOneActionOnly()
    {
        var map = new ShortcutMap();
        var f5 = new ShortcutChord(Key.F5, ModifierKeys.None);
        Assert.Equal(ShortcutAssign.Conflict, map.TryAssign(ShortcutCatalog.CartWallButton(1), f5, out var owner));
        Assert.Equal(ShortcutCatalog.RundownStart, owner);
        Assert.Null(map.ChordOf(ShortcutCatalog.CartWallButton(1)));

        // Réaffecter la même touche à la même action n'est pas un conflit ; la retirer la libère.
        Assert.Equal(ShortcutAssign.Done, map.TryAssign(ShortcutCatalog.RundownStart, f5, out _));
        Assert.Equal(ShortcutAssign.Done, map.TryAssign(ShortcutCatalog.RundownStart, null, out _));
        Assert.Equal(ShortcutAssign.Done, map.TryAssign(ShortcutCatalog.CartWallButton(1), f5, out _));
        Assert.Equal(ShortcutCatalog.CartWallButton(1), map.ActionOf(f5));
    }

    [Fact]
    public void UnknownActionIsRefused() =>
        Assert.Equal(ShortcutAssign.UnknownAction, new ShortcutMap().TryAssign("nope", new(Key.F2, ModifierKeys.None), out _));

    [Fact]
    public void CatalogIdsAreUniqueAndDefaultsAreValid()
    {
        Assert.Equal(ShortcutCatalog.All.Count, ShortcutCatalog.All.Select(a => a.Id).Distinct().Count());
        Assert.Equal(ShortcutCatalog.Defaults.Count, ShortcutCatalog.Defaults.Values.Distinct().Count());
        foreach (var (id, chord) in ShortcutCatalog.Defaults)
        {
            Assert.NotNull(ShortcutCatalog.Find(id));
            Assert.False(chord.IsReserved);
        }
        Assert.Equal(ShortcutKind.Hold, ShortcutCatalog.Find(ShortcutCatalog.Panic)!.Kind);
        Assert.Equal(CartGridLayout.MaxSize * CartGridLayout.MaxSize,
            ShortcutCatalog.All.Count(a => a.Id.StartsWith("cartwall.button.", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ChangesAreSavedAndReadBackIncludingRemovedDefaults()
    {
        var (settings, preferences) = await OpenAsync();
        Assert.True(await preferences.LoadAsync(default));
        preferences.Map.TryAssign(ShortcutCatalog.CartWallButton(3), new(Key.F14, ModifierKeys.None), out _);
        preferences.Map.TryAssign(ShortcutCatalog.RundownStop, null, out _);
        preferences.Map.TryAssign(ShortcutCatalog.RundownStart, new(Key.F15, ModifierKeys.Control), out _);
        await preferences.SaveAsync(default);

        var other = new ShortcutPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(new ShortcutChord(Key.F14, ModifierKeys.None), other.Map.ChordOf(ShortcutCatalog.CartWallButton(3)));
        Assert.Null(other.Map.ChordOf(ShortcutCatalog.RundownStop));
        Assert.Equal(new ShortcutChord(Key.F15, ModifierKeys.Control), other.Map.ChordOf(ShortcutCatalog.RundownStart));
        Assert.Equal(new ShortcutChord(Key.F12, ModifierKeys.None), other.Map.ChordOf(ShortcutCatalog.Panic));
    }

    [Fact]
    public async Task AKeyChosenBeforeTheMarkerDefaultKeepsItsAction()
    {
        var (settings, preferences) = await OpenAsync();
        var f9 = new ShortcutChord(Key.F9, ModifierKeys.None);
        preferences.Map.TryAssign(ShortcutCatalog.PortalMarker, null, out _);
        preferences.Map.TryAssign(ShortcutCatalog.CartWallButton(1), f9, out _);
        // Réglage d'avant le marqueur : aucune entrée pour lui.
        await settings.SetAsync("shortcuts.v1", $"{{\"{ShortcutCatalog.CartWallButton(1)}\":\"F9\"}}", default);

        var other = new ShortcutPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(f9, other.Map.ChordOf(ShortcutCatalog.CartWallButton(1)));
        Assert.Null(other.Map.ChordOf(ShortcutCatalog.PortalMarker));
    }

    [Fact]
    public async Task ASwapBetweenTwoActionsSurvivesTheRoundTrip()
    {
        var (settings, preferences) = await OpenAsync();
        var f5 = new ShortcutChord(Key.F5, ModifierKeys.None);
        var f6 = new ShortcutChord(Key.F6, ModifierKeys.None);
        preferences.Map.TryAssign(ShortcutCatalog.RundownStart, null, out _);
        preferences.Map.TryAssign(ShortcutCatalog.RundownStop, f5, out _);
        preferences.Map.TryAssign(ShortcutCatalog.RundownStart, f6, out _);
        await preferences.SaveAsync(default);

        var other = new ShortcutPreferences(settings);
        Assert.True(await other.LoadAsync(default));
        Assert.Equal(f6, other.Map.ChordOf(ShortcutCatalog.RundownStart));
        Assert.Equal(f5, other.Map.ChordOf(ShortcutCatalog.RundownStop));
    }

    [Theory]
    [InlineData("\"texte\"")]
    [InlineData("[]")]
    [InlineData("null")]
    public async Task UnreadableSettingKeepsDefaults(string json)
    {
        var (settings, preferences) = await OpenAsync();
        await settings.SetAsync(ShortcutPreferences.Key, json, default);
        Assert.False(await preferences.LoadAsync(default));
        Assert.Equal(new ShortcutChord(Key.F5, ModifierKeys.None), preferences.Map.ChordOf(ShortcutCatalog.RundownStart));
    }

    [Fact]
    public async Task BadEntriesAreIgnoredAndTheOthersApply()
    {
        var (settings, preferences) = await OpenAsync();
        await settings.SetAsync(ShortcutPreferences.Key,
            """
            {"rundown.start":"F11","cartwall.button.1":"F14","cartwall.button.2":"F14","ghost":"F2","rundown.stop":"Banane"}
            """, default);
        Assert.False(await preferences.LoadAsync(default));
        // Touche réservée ou illisible : la touche par défaut revient. Doublon : la première entrée gagne, l'autre reste sans touche.
        Assert.Equal(new ShortcutChord(Key.F5, ModifierKeys.None), preferences.Map.ChordOf(ShortcutCatalog.RundownStart));
        Assert.Equal(new ShortcutChord(Key.F6, ModifierKeys.None), preferences.Map.ChordOf(ShortcutCatalog.RundownStop));
        Assert.Equal(new ShortcutChord(Key.F14, ModifierKeys.None), preferences.Map.ChordOf(ShortcutCatalog.CartWallButton(1)));
        Assert.Null(preferences.Map.ChordOf(ShortcutCatalog.CartWallButton(2)));
    }

    [Fact]
    public void AKeyRunsItsActionOnceAndIgnoresAutoRepeat()
    {
        var map = new ShortcutMap();
        var service = new ShortcutService(map, new PanicHold(TimeProvider.System));
        int runs = 0;
        service.Register(ShortcutCatalog.RundownStart, () => runs++);
        var f5 = new ShortcutChord(Key.F5, ModifierKeys.None);

        Assert.True(service.OnKeyDown(f5, false, false));
        Assert.True(service.OnKeyDown(f5, true, false));
        Assert.True(service.OnKeyDown(f5, true, false));
        Assert.Equal(1, runs);
        Assert.False(service.OnKeyDown(new ShortcutChord(Key.F13, ModifierKeys.None), false, false));
    }

    [Fact]
    public void TypingInATextBoxIgnoresPlainLettersButNotFunctionKeysOrCtrlCombinations()
    {
        var map = new ShortcutMap();
        map.TryAssign(ShortcutCatalog.CartWallButton(1), new(Key.Q, ModifierKeys.None), out _);
        map.TryAssign(ShortcutCatalog.CartWallButton(2), new(Key.Q, ModifierKeys.Control), out _);
        var service = new ShortcutService(map, new PanicHold(TimeProvider.System));
        int runs = 0;
        service.Register(ShortcutCatalog.CartWallButton(1), () => runs++);
        service.Register(ShortcutCatalog.CartWallButton(2), () => runs += 10);
        service.Register(ShortcutCatalog.RundownStart, () => runs += 100);

        Assert.False(service.OnKeyDown(new(Key.Q, ModifierKeys.None), false, true));
        Assert.True(service.OnKeyDown(new(Key.Q, ModifierKeys.Control), false, true));
        Assert.True(service.OnKeyDown(new(Key.F5, ModifierKeys.None), false, true));
        Assert.Equal(110, runs);
        Assert.True(service.OnKeyDown(new(Key.Q, ModifierKeys.None), false, false));
        Assert.Equal(111, runs);
    }

    [Fact]
    public void AFailingActionNeverEscapesTheKeyHandler()
    {
        var service = new ShortcutService(new ShortcutMap(), new PanicHold(TimeProvider.System));
        service.Register(ShortcutCatalog.RundownStart, () => throw new InvalidOperationException("boom"));
        Assert.True(service.OnKeyDown(new(Key.F5, ModifierKeys.None), false, false));
    }

    [Fact]
    public void PanicKeyFeedsTheLongPressAndReleasingItCancels()
    {
        var clock = new ManualTime();
        var hold = new PanicHold(clock);
        var service = new ShortcutService(new ShortcutMap(), hold);
        var f12 = new ShortcutChord(Key.F12, ModifierKeys.None);

        Assert.True(service.OnKeyDown(f12, false, false));
        clock.Advance(1.0);
        Assert.True(service.OnKeyDown(f12, true, false)); // l'autorepeat ne réarme pas l'appui
        Assert.False(hold.Poll());
        service.OnKeyUp(Key.F12);
        Assert.False(hold.IsHolding);
        clock.Advance(2.0);
        Assert.False(hold.Poll());

        service.OnKeyDown(f12, false, false);
        clock.Advance(1.5);
        Assert.True(hold.Poll());
        Assert.False(hold.Poll());
        service.OnKeyUp(Key.F5); // une autre touche relâchée ne coupe pas l'appui
        Assert.True(hold.IsHolding);
        service.ReleaseHold();
        Assert.False(hold.IsHolding);
    }

    public void Dispose() => directory.Delete(true);
}

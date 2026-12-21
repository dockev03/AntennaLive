using System.Runtime.InteropServices;
using AntennaLive.Audio;
using AntennaLive.Core;
using AntennaLive.Data;
using AntennaLive.Remote;
using NAudio.Wave;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Télécommande côté studio (ANI-10, ADR-76) : appuis à distance sur le vrai cart wall, délai, instantané.</summary>
public sealed class RemoteStudioTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
    private readonly StudioPlayers players = new();
    private readonly StudioDatabase database;
    private readonly CartWallRepository wall;
    private CartWallViewModel? shown;
    private long page;

    public RemoteStudioTests()
    {
        database = new StudioDatabase(Path.Combine(directory.FullName, "studio.db"));
        wall = new CartWallRepository(database);
    }

    public void Dispose()
    {
        players.DisposeAsync().AsTask().GetAwaiter().GetResult();
        directory.Delete(true);
    }

    private async Task<long> AddMediaAsync(string title)
    {
        string path = Path.Combine(directory.FullName, title + ".wav");
        using (var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(Player.SampleRate, 2)))
            writer.WriteSamples(Enumerable.Repeat(.25f, 5 * Player.SampleRate * 2).ToArray(), 0, 5 * Player.SampleRate * 2);
        var media = new MediaRepository(database);
        await media.SaveBatchAsync([new(0, path, title, "Station", null, null, null, TimeSpan.FromSeconds(5).Ticks, null)], default);
        return (await media.ListAsync(default)).Single(item => item.Title == title).Id;
    }

    private async Task<(RemoteCartWall Remote, CartWallViewModel Model, long A, long B)> OpenAsync(bool online = true)
    {
        await database.InitializeAsync(default);
        page = (await wall.ListPagesAsync(default))[0].Id;
        long a = await AddMediaAsync("A"), b = await AddMediaAsync("B");
        await wall.AssignAsync(page, 0, 0, a, default);
        await wall.AssignAsync(page, 0, 1, b, default);
        await wall.SetLaneAsync(page, 0, 1, CartLane.B, default);
        var model = new CartWallViewModel(wall, players, () => online, new CartWallPreferences(new SettingRepository(database)));
        await model.LoadFadeAsync(default);
        var remote = new RemoteCartWall(wall, players, model, () => shown);
        await remote.RefreshAsync([page], default);
        return (remote, model, a, b);
    }

    private void Render(int frames = 100)
    {
        foreach (var lane in CartLanes.All)
            players[CartLanes.Player(lane)].Read(MemoryMarshal.AsBytes(new float[2 * frames].AsSpan()));
    }

    private RemoteCell Cell(RemoteCartWall remote, int column) => remote.Snapshot()[page].Cells.Single(c => c.Row == 0 && c.Column == column);
    private RemoteCommand Press(int column, long media) => new(true, page, 0, column, media);
    private RemoteCommand StopCell(int column, long media) => new(false, page, 0, column, media);
    private PlayerState State(PlayerId id) => players[id].Snapshot.State;

    [Fact]
    public async Task APressStartsTheSoundWithTheWindowClosedAndLightsTheCell()
    {
        var (remote, _, a, _) = await OpenAsync();
        Assert.Equal(RemoteResult.Done, await remote.ExecuteAsync(Press(0, a), default));
        Render();
        Assert.Equal(PlayerState.Playing, State(PlayerId.WallA));
        Assert.True(Cell(remote, 0).Playing);
        Assert.InRange(Cell(remote, 0).RemainingMs, 4900, 5000);
        Assert.False(Cell(remote, 1).Playing);

        await remote.RefreshAsync([page], default); // Relire la page ne perd pas le son en cours.
        Assert.True(Cell(remote, 0).Playing);
    }

    [Fact]
    public async Task StopActsOnlyOnTheCellThatPlays()
    {
        var (remote, _, a, b) = await OpenAsync();
        await remote.ExecuteAsync(Press(0, a), default);
        await remote.ExecuteAsync(Press(1, b), default);
        Render();
        Assert.Equal(RemoteResult.Done, await remote.ExecuteAsync(StopCell(1, b), default));
        Render(20_000);
        Assert.Equal(PlayerState.Playing, State(PlayerId.WallA));
        Assert.False(Cell(remote, 1).Playing);
    }

    [Fact]
    public async Task ACellChangedInTheStudioStartsNothing()
    {
        var (remote, _, a, b) = await OpenAsync();
        await wall.AssignAsync(page, 0, 0, b, default);
        await remote.RefreshAsync([page], default);
        Assert.Equal(RemoteResult.Changed, await remote.ExecuteAsync(Press(0, a), default));
        Assert.Equal(RemoteResult.Changed, await remote.ExecuteAsync(new(true, page, 3, 3, a), default));
        Assert.Equal(RemoteResult.Changed, await remote.ExecuteAsync(new(true, page + 1, 0, 0, a), default));
        Render();
        Assert.Equal(PlayerState.Empty, State(PlayerId.WallA));
    }

    [Fact]
    public async Task TheCellOnScreenAndTheTabletLightTogether()
    {
        var (remote, model, a, _) = await OpenAsync();
        await model.LoadAsync();
        shown = model;
        await remote.ExecuteAsync(Press(0, a), default);
        Render();
        model.Refresh();
        Assert.True(model.Buttons[0].IsPlaying);
        Assert.True(Cell(remote, 0).Playing);
    }

    [Fact]
    public async Task AnOfflineOutputOrALateOrderIsRefused()
    {
        var (remote, _, a, _) = await OpenAsync();
        Assert.Equal(RemoteResult.Late, await remote.ExecuteAsync(Press(0, a), new CancellationToken(true)));
        Render();
        Assert.Equal(PlayerState.Empty, State(PlayerId.WallA));
        var offline = new CartWallViewModel(wall, players, () => false, new CartWallPreferences(new SettingRepository(database)));
        var silent = new RemoteCartWall(wall, players, offline, () => null);
        await silent.RefreshAsync([page], default);
        Assert.Equal(RemoteResult.Refused, await silent.ExecuteAsync(Press(0, a), default));
    }

    [Fact]
    public async Task ClosingTheWindowClearsTheModelButKeepsItUsable()
    {
        var (remote, model, a, _) = await OpenAsync();
        await model.LoadAsync();
        model.SetLocked(true);
        model.Leave();
        Assert.False(model.IsLocked);
        Assert.Empty(model.Pages);
        Assert.Empty(model.Presenters);
        Assert.Empty(model.Buttons);
        Assert.Equal(RemoteResult.Done, await remote.ExecuteAsync(Press(0, a), default));
        await model.LoadAsync();
        Assert.Equal("A", model.Buttons[0].Title);
        Assert.NotNull(model.SelectedPresenter);
    }

    [Fact]
    public async Task ACommandTheStudioDoesNotTakeWithinASecondIsDropped()
    {
        var bridge = new RemoteStudioBridge(TimeProvider.System);
        Assert.Equal(RemoteResult.Refused, await bridge.PressAsync(1, 0, 0, 1, default)); // Studio pas encore ouvert.

        int executed = 0;
        var queued = new List<Func<Task<RemoteResult>>>();
        bridge.Attach((action, token) =>
        {
            queued.Add(action); // Interface bloquée : l'action attend son tour.
            var result = new TaskCompletionSource<RemoteResult>();
            token.Register(() => result.TrySetCanceled(token));
            return result.Task;
        }, (_, _) => { executed++; return Task.FromResult(RemoteResult.Done); });
        Assert.Equal(RemoteResult.Late, await bridge.PressAsync(1, 0, 0, 1, default));
        Assert.Single(queued);
        Assert.Equal(0, executed);

        bridge.Attach((action, _) => action(), (command, _) =>
        {
            executed++;
            Assert.Equal(new RemoteCommand(false, 1, 2, 3, 4), command);
            return Task.FromResult(RemoteResult.Done);
        });
        Assert.Equal(RemoteResult.Done, await bridge.StopAsync(1, 2, 3, 4, default));
        Assert.Equal(1, executed);
    }

    [Fact]
    public void TheFirewallRuleIsLimitedToThisProgramAndTheLocalPrivateNetwork()
    {
        string command = WindowsFirewall.Command(@"C:\Program Files\AntennaLive\AntennaLive.App.exe", 8443);
        foreach (var part in new[] { "dir=in", "protocol=TCP", "localport=8443", "profile=private", "remoteip=localsubnet",
            "program=\"C:\\Program Files\\AntennaLive\\AntennaLive.App.exe\"", "name=\"AntennaLive Remote 8443\"" })
            Assert.Contains(part, command);
    }
}

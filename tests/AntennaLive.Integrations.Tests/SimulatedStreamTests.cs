using AntennaLive.Tools.AzuraCast;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Flux public simulé du retour H24 (AZC-12) : débit, démarrage lent et coupure pendant l'écoute.</summary>
public sealed class SimulatedStreamTests
{
    private static readonly byte[] Loop = [.. Enumerable.Range(0, 1000).Select(i => (byte)i)];
    private const int Rate = 4000;

    [Fact]
    public async Task SendsOneSecondAheadThenLoopsUntilTheListenerLeaves()
    {
        var stream = new SimulatedStream(Loop, Rate);
        Assert.True(stream.TryOpen(out int session, out var wait));
        Assert.Equal(TimeSpan.Zero, wait);
        using var body = new MemoryStream();
        using var leave = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
        long sent = await ServeAsync(stream, body, session, wait, leave.Token);
        Assert.True(sent >= Rate, $"{sent} octets");
        Assert.Equal(Loop[..1000], body.ToArray()[..1000]);
        Assert.Equal(Loop[..1000], body.ToArray()[1000..2000]); // Boucle sans fin.
        Assert.Equal(0, stream.Listeners);
    }

    [Fact]
    public async Task ACutClosesListeningAndRefusesNewListenersUntilRestored()
    {
        var stream = new SimulatedStream(Loop, Rate);
        Assert.True(stream.TryOpen(out int session, out var wait));
        using var body = new MemoryStream();
        var serving = ServeAsync(stream, body, session, wait, CancellationToken.None);
        await FakeWaitAsync(() => stream.Listeners == 1);
        stream.Cut();
        Assert.True(await serving >= Rate);
        Assert.False(stream.TryOpen(out _, out _));

        stream.Restore();
        Assert.True(stream.TryOpen(out _, out _));
    }

    [Fact]
    public async Task ASlowStartWaitsBeforeTheFirstByte()
    {
        var stream = new SimulatedStream(Loop, Rate);
        Assert.Contains("2 s", SimulatorCommands.Execute(new SimulatedStation("radio") { Stream = stream }, "flux retard 2", DateTimeOffset.UtcNow));
        Assert.True(stream.TryOpen(out int session, out var wait));
        Assert.Equal(TimeSpan.FromSeconds(2), wait);
        using var body = new MemoryStream();
        using var leave = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        Assert.Equal(0, await ServeAsync(stream, body, session, wait, leave.Token));
    }

    [Fact]
    public void CommandsDriveTheStream()
    {
        var station = new SimulatedStation("radio") { Stream = new SimulatedStream(Loop, Rate) };
        var now = DateTimeOffset.UtcNow;
        Assert.Contains("coupé", SimulatorCommands.Execute(station, "flux coupe", now));
        Assert.True(station.Stream.IsCut);
        Assert.Contains("disponible", SimulatorCommands.Execute(station, "flux ok", now));
        Assert.False(station.Stream.IsCut);
        Assert.StartsWith("Commandes", SimulatorCommands.Execute(station, "flux retard 999", now));
        Assert.Contains("indisponible", SimulatorCommands.Execute(new SimulatedStation("radio"), "flux", now));
    }

    private static async Task<long> ServeAsync(SimulatedStream stream, Stream body, int session, TimeSpan wait, CancellationToken token)
    {
        try
        {
            return await stream.ServeAsync(body, session, wait, TimeProvider.System, token);
        }
        catch (OperationCanceledException)
        {
            return body.Length;
        }
    }

    private static async Task FakeWaitAsync(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }
}

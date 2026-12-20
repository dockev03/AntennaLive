using System.Collections.Concurrent;
using AntennaLive.Core;
using AntennaLive.Data;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Enregistrement automatique (CON-16) : groupé, ordonné, réessayé, terminé à la fermeture.</summary>
public sealed class RundownAutosaveTests
{
    private static readonly TimeSpan Never = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(20);

    private readonly ConcurrentQueue<(long Id, string Title)> writes = new();
    private string content = "";
    private volatile int failures;
    private TaskCompletionSource? gate;

    private RundownAutosave Create(TimeSpan delay) => new(async (id, items) =>
    {
        if (gate is { } blocked)
            await blocked.Task.ConfigureAwait(false);
        if (failures > 0)
        {
            failures--;
            throw new IOException();
        }
        writes.Enqueue((id, items.Single().Title));
        return true;
    }, () => [new(Guid.NewGuid(), RundownItemKind.Note, null, content, null, default, default, null)], delay, Soon);

    private void Edit(RundownAutosave autosave, string value)
    {
        content = value;
        autosave.Changed();
    }

    [Fact]
    public async Task CloseEditsAreGroupedInOneWrite()
    {
        var autosave = Create(TimeSpan.FromMilliseconds(200));
        autosave.Switch(1);
        for (int i = 1; i <= 5; i++)
            Edit(autosave, $"v{i}");
        await FaderStudio.UntilAsync(() => !writes.IsEmpty, "enregistrement");
        Assert.Equal([(1, "v5")], writes);
        Assert.True(await autosave.FlushAsync());
        Assert.Single(writes);
    }

    [Fact]
    public async Task NothingIsWrittenBeforeARundownIsOpen()
    {
        var autosave = Create(Soon);
        Edit(autosave, "perdu");
        Assert.True(await autosave.FlushAsync());
        Assert.Empty(writes);
    }

    [Fact]
    public async Task AFailureIsReportedThenRetried()
    {
        var results = new ConcurrentQueue<bool>();
        failures = 1;
        var autosave = Create(Soon);
        autosave.Saved += results.Enqueue;
        autosave.Switch(1);
        Edit(autosave, "v1");
        await FaderStudio.UntilAsync(() => results.Count == 2, "nouvel essai");
        Assert.Equal([false, true], results);
        Assert.Equal([(1, "v1")], writes);
    }

    [Fact]
    public async Task SwitchingWritesTheOldRundownUnderItsOwnIdentifier()
    {
        var autosave = Create(Never);
        autosave.Switch(1);
        Edit(autosave, "ancien");
        autosave.Switch(2);
        Edit(autosave, "nouveau");
        Assert.True(await autosave.FlushAsync());
        Assert.Equal([(1, "ancien"), (2, "nouveau")], writes);
    }

    [Fact]
    public async Task ClosingFinishesPendingWritesInOrder()
    {
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var autosave = Create(Never);
        autosave.Switch(1);
        Edit(autosave, "v1");
        var first = autosave.FlushAsync();
        Edit(autosave, "v2");
        var release = Task.Run(async () =>
        {
            await Task.Delay(50);
            gate.SetResult();
        });
        autosave.Close(TimeSpan.FromSeconds(5));
        Assert.Equal([(1, "v1"), (1, "v2")], writes);
        await release;
        Assert.True(await first);
        Edit(autosave, "après");
        Assert.Equal(2, writes.Count);
    }

    [Fact]
    public void AStuckWriteDoesNotBlockTheShutdown()
    {
        gate = new();
        var autosave = Create(Never);
        autosave.Switch(1);
        Edit(autosave, "v1");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        autosave.Close(TimeSpan.FromMilliseconds(50));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        Assert.Empty(writes);
    }

    [Fact]
    public async Task AHeldAutosaveWritesNothingAndForgetsWhatChangedMeanwhile()
    {
        var autosave = Create(Soon);
        autosave.Switch(1);
        autosave.Held = true;
        Edit(autosave, "répétition");
        await Task.Delay(150);
        Assert.True(await autosave.FlushAsync());
        Assert.True(writes.IsEmpty);

        autosave.Held = false;
        await Task.Delay(100);
        Assert.True(writes.IsEmpty); // Ce qui a changé pendant la suspension est oublié.
        Edit(autosave, "retour");
        await FaderStudio.UntilAsync(() => !writes.IsEmpty, "enregistrement après la reprise");
        Assert.Equal((1L, "retour"), Assert.Single(writes));
    }
}

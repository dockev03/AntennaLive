using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

public sealed class UndoHistoryTests
{
    private sealed class Item(string name)
    {
        public string Name { get; } = name;
        public bool Locked { get; init; }
    }

    [Fact]
    public void UndoReturnsTheStateBeforeAndRedoComesBack()
    {
        var history = new UndoHistory<string>();
        history.Record("a");
        history.Record("ab");

        Assert.True(history.TryUndo("abc", out var first));
        Assert.Equal("ab", first);
        Assert.True(history.TryUndo("ab", out var second));
        Assert.Equal("a", second);
        Assert.False(history.CanUndo);

        Assert.True(history.TryRedo("a", out var again));
        Assert.Equal("ab", again);
        Assert.True(history.TryRedo("ab", out var last));
        Assert.Equal("abc", last);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void ANewChangeEmptiesTheRedoStack()
    {
        var history = new UndoHistory<int>();
        history.Record(1);
        history.TryUndo(2, out _);
        Assert.True(history.CanRedo);

        history.Record(1);

        Assert.False(history.CanRedo);
    }

    [Fact]
    public void TheHistoryKeepsAtMostFiftyStepsAndDropsTheOldest()
    {
        var history = new UndoHistory<int>();
        for (int i = 0; i < 60; i++)
            history.Record(i);

        int count = 0;
        int last = -1;
        while (history.TryUndo(-1, out var state))
        {
            count++;
            last = state;
        }

        Assert.Equal(50, count);
        Assert.Equal(10, last);
    }

    [Fact]
    public void RecordingTheSameStateTwiceKeepsOneStep()
    {
        var history = new UndoHistory<int>();
        Assert.True(history.Record(7));
        Assert.False(history.Record(7));

        Assert.True(history.TryUndo(8, out _));
        Assert.False(history.CanUndo);
    }

    [Fact]
    public void ClearForgetsEverything()
    {
        var history = new UndoHistory<int>();
        history.Record(1);
        history.TryUndo(2, out _);
        history.Clear();

        Assert.False(history.CanUndo);
        Assert.False(history.CanRedo);
    }

    [Fact]
    public void RestoringTheTailBringsBackARemovedItemAtItsPlace()
    {
        Item a = new("a"), b = new("b"), c = new("c");

        var plan = TailRestore.Plan([a, c], 0, [a, b, c], item => item.Locked);

        Assert.Equal([a, b, c], plan);
    }

    [Fact]
    public void RestoringTheTailRemovesWhatWasAddedAfterTheState()
    {
        Item a = new("a"), b = new("b"), added = new("added");

        var plan = TailRestore.Plan([a, added, b], 0, [a, b], item => item.Locked);

        Assert.Equal([a, b], plan);
    }

    [Fact]
    public void TheFrozenPartNeverMovesAndPlayedItemsAreNotPutBack()
    {
        Item played = new("played"), a = new("a"), b = new("b");

        // L'état gardé datait d'avant que « played » parte : il ne doit ni revenir dans la file ni sortir de la partie figée.
        var plan = TailRestore.Plan([played, b], 1, [played, a, b], item => item.Locked);

        Assert.Equal([played, a, b], plan);
        Assert.Same(played, plan[0]);
        Assert.Single(plan, item => ReferenceEquals(item, played));
    }

    [Fact]
    public void ALockedItemIsNotRemovedEvenIfTheStateDidNotHaveIt()
    {
        Item a = new("a"), required = new("required") { Locked = true };

        var plan = TailRestore.Plan([a, required], 0, [a], item => item.Locked);

        Assert.Equal([a, required], plan);
    }
}

using AntennaLive.Core;
using Xunit;

namespace AntennaLive.App.Tests;

/// <summary>Rechargement d'un conducteur modifié au portail (POR-12).</summary>
public sealed class PortalRundownMergeTests
{
    private readonly Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();

    private static PortalMergeLine<string> Line(string row, Guid? id = null, bool modified = false) => new(row, id, modified);

    [Fact]
    public void UntouchedRundownFollowsThePortalWithoutQuestion()
    {
        var result = PortalRundownMerge.Merge([Line("a", a), Line("b", b)], [Line("b'", b), Line("c", c)], [a, b],
            new HashSet<Guid>());

        Assert.Equal(["b'", "c"], result.Rows);
        Assert.Equal(0, result.Overwritten);
    }

    [Fact]
    public void PlayedLinesNeverComeBackAndStudioLinesStay()
    {
        var result = PortalRundownMerge.Merge([Line("ajout tête"), Line("b", b), Line("ajout")],
            [Line("a'", a), Line("b'", b), Line("c", c)], [a, b], new HashSet<Guid> { a });

        Assert.Equal(["ajout tête", "b'", "ajout", "c"], result.Rows);
        Assert.Equal(0, result.Overwritten);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void StudioWorkOnPortalLinesIsCounted(bool modified, bool removed, bool moved)
    {
        PortalMergeLine<string>[] upcoming = removed ? [Line("a", a)]
            : moved ? [Line("b", b), Line("a", a)]
            : [Line("a", a, modified), Line("b", b)];

        var result = PortalRundownMerge.Merge(upcoming, [Line("a'", a), Line("b'", b)], [a, b], new HashSet<Guid>());

        Assert.Equal(1, result.Overwritten);
        Assert.Equal(["a'", "b'"], result.Rows);
    }
}

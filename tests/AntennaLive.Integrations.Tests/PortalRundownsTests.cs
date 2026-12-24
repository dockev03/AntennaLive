using System.Text;
using AntennaLive.Integrations.Portal;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Conducteurs du portail (POR-10) et empreinte qui signale un changement (POR-12).</summary>
public sealed class PortalRundownsTests
{
    private static PortalRundown Parse(string label, int block = 1, string type = "note", int line = 2) =>
        Assert.Single(PortalRundownDay.Parse(Encoding.UTF8.GetBytes($$"""
        {"version":1,"date":"2026-12-17","rundowns":[{"id":"6b0f6f0e-0000-0000-0000-000000000009",
        "blockKey":"6b0f6f0e-0000-0000-0000-00000000000{{block}}","show":"La Matinale",
        "kind":"live","start":"2026-12-17T06:00:00Z","end":"2026-12-17T08:00:00Z","orphan":false,"lines":[
        {"id":"6b0f6f0e-0000-0000-0000-00000000000{{line}}","type":"{{type}}","label":"{{label}}","artist":null,"durationSeconds":0,
        "fixedAt":null,"toCut":false,"planItemId":{{(type == "ad_break" ? "\"6b0f6f0e-0000-0000-0000-000000000007\"" : "null")}},"sound":null}]}]}
        """)).Rundowns);

    [Fact]
    public void FingerprintChangesOnlyWithTheContent()
    {
        Assert.Equal(Parse("Météo").Fingerprint, Parse("Météo").Fingerprint);
        Assert.NotEqual(Parse("Météo").Fingerprint, Parse("Route").Fingerprint);
    }

    [Fact]
    public void ReplacedSlotKeepsTheRundownAndSignalsNothing()
    {
        var before = Parse("Météo");
        var after = Parse("Météo", block: 5);

        Assert.Equal(before.Id, after.Id);
        Assert.NotEqual(before.BlockKey, after.BlockKey);
        Assert.Equal(before.Fingerprint, after.Fingerprint);
    }

    [Fact]
    public void AdBreakLineIsFollowedByItsPlanItem()
    {
        var before = Parse("Écran", type: "ad_break", line: 2);
        var after = Parse("Écran", type: "ad_break", line: 3);

        Assert.Equal(before.Lines[0].PlanItemId, after.Lines[0].Id);
        Assert.Equal(before.Lines[0].Id, after.Lines[0].Id);
        Assert.Equal(before.Fingerprint, after.Fingerprint);
    }
}

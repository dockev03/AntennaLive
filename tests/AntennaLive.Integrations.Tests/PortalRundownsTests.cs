using System.Text;
using AntennaLive.Integrations.Portal;
using Xunit;

namespace AntennaLive.Integrations.Tests;

/// <summary>Conducteurs du portail (POR-10) et empreinte qui signale un changement (POR-12).</summary>
public sealed class PortalRundownsTests
{
    private static PortalRundown Parse(string label) => Assert.Single(PortalRundownDay.Parse(Encoding.UTF8.GetBytes($$"""
        {"version":1,"date":"2026-12-17","rundowns":[{"blockKey":"6b0f6f0e-0000-0000-0000-000000000001","show":"La Matinale",
        "kind":"live","start":"2026-12-17T06:00:00Z","end":"2026-12-17T08:00:00Z","orphan":false,"lines":[
        {"id":"6b0f6f0e-0000-0000-0000-000000000002","type":"note","label":"{{label}}","artist":null,"durationSeconds":0,
        "fixedAt":null,"toCut":false,"planItemId":null,"sound":null}]}]}
        """)).Rundowns);

    [Fact]
    public void FingerprintChangesOnlyWithTheContent()
    {
        Assert.Equal(Parse("Météo").Fingerprint, Parse("Météo").Fingerprint);
        Assert.NotEqual(Parse("Météo").Fingerprint, Parse("Route").Fingerprint);
    }
}

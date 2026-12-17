using AntennaLive.Integrations.OnAirDesk;
using Xunit;

namespace AntennaLive.Integrations.Tests;

public sealed class OnAirDeskNetworkTests
{
    [Theory]
    [InlineData("https://desk.studio", true)]
    [InlineData("https://192.168.0.5", true)]
    [InlineData("https://[fd00::7]", true)]
    [InlineData("https://[2001:4860::7]", false)]
    [InlineData("https://[::ffff:8.8.8.8]", false)]
    [InlineData("https://8.8.8.8", false)]
    [InlineData("https://172.32.0.1", false)]
    [InlineData("http://desk.studio", false)]
    [InlineData("https://user@desk.studio", false)]
    [InlineData("https://desk.studio?token=example", false)]
    public void EndpointRequiresInternalHttps(string address, bool expected) =>
        Assert.Equal(expected, OnAirDeskNetwork.IsEndpoint(new Uri(address)));

    [Theory]
    [InlineData("http://127.0.0.1:8080")]
    [InlineData("https://127.0.0.1:8081")]
    [InlineData("https://192.168.1.2:8080")]
    public async Task ClientRejectsRequestsToOtherOrigins(string address)
    {
        using var client = OnAirDeskNetwork.CreateClient(new Uri("https://127.0.0.1:8080"));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(address));
        Assert.Equal("Unexpected OnAir-Desk request destination.", error.Message);
    }
}

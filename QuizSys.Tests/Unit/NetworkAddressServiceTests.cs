namespace QuizSys.Tests.Unit;

using System.Net;

using QuizSys.Core.Services;

public sealed class NetworkAddressServiceTests
{
    [Theory]
    [InlineData("10.0.0.1", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.255", true)]
    [InlineData("192.168.1.25", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("169.254.1.1", false)]
    public void IsPrivate_DetectsPrivateRanges(string ip, bool expected)
    {
        Assert.Equal(expected, NetworkAddressService.IsPrivate(IPAddress.Parse(ip)));
    }

    [Fact]
    public void IsLinkLocal_DetectsApipaRange()
    {
        Assert.True(NetworkAddressService.IsLinkLocal(IPAddress.Parse("169.254.3.4")));
        Assert.False(NetworkAddressService.IsLinkLocal(IPAddress.Parse("192.168.1.1")));
    }

    [Fact]
    public void GetUrls_InvalidPort_ReturnsEmpty()
    {
        var service = new NetworkAddressService();
        Assert.Empty(service.GetUrls(0));
    }

    [Fact]
    public void GetUrls_IncludesLocalhostAndPort()
    {
        var service = new NetworkAddressService();

        var urls = service.GetUrls(8080);

        Assert.Contains(urls, url => url.Url == "http://localhost:8080");
    }
}

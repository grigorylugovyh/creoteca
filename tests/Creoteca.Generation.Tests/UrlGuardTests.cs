using System.Net;
using Creoteca.Generation.Ingest;

namespace Creoteca.Generation.Tests;

public class UrlGuardTests
{
    static UrlGuard Guard(params string[] addresses) =>
        new(_ => Task.FromResult(addresses.Select(IPAddress.Parse).ToArray()));

    [Theory]
    [InlineData("ftp://example.com/")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    public async Task RejectsNonHttpSchemes(string url)
    {
        await Assert.ThrowsAsync<BlockedUrlException>(() => Guard("93.184.215.14").CheckAsync(new Uri(url)));
    }

    [Theory]
    [InlineData("http://localhost/")]
    [InlineData("http://app.localhost/")]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://0.0.0.0/")]
    [InlineData("http://10.1.2.3/")]
    [InlineData("http://172.20.0.5/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://100.64.0.1/")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[fe80::1]/")]
    [InlineData("http://[fd00::1]/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]
    [InlineData("http://[64:ff9b::a00:1]/")]
    [InlineData("http://2130706433/")]
    public async Task RejectsLocalAndPrivateAddresses(string url)
    {
        await Assert.ThrowsAsync<BlockedUrlException>(() => Guard("93.184.215.14").CheckAsync(new Uri(url)));
    }

    [Fact]
    public async Task RejectsHostResolvingToPrivateAddress()
    {
        await Assert.ThrowsAsync<BlockedUrlException>(() => Guard("10.0.0.7").CheckAsync(new Uri("https://intranet.example.com/")));
    }

    [Fact]
    public async Task RejectsHostWithAnyPrivateAddress()
    {
        await Assert.ThrowsAsync<BlockedUrlException>(() => Guard("93.184.215.14", "127.0.0.1").CheckAsync(new Uri("https://mixed.example.com/")));
    }

    [Fact]
    public async Task RejectsHostThatDoesNotResolve()
    {
        await Assert.ThrowsAsync<BlockedUrlException>(() => Guard().CheckAsync(new Uri("https://nowhere.example.com/")));
    }

    [Theory]
    [InlineData("https://sangat.yoga/", "93.184.215.14")]
    [InlineData("http://shop.example.com:8080/item", "2606:2800:21f:cb07:6820:80da:af6b:8b2c")]
    [InlineData("https://93.184.215.14/", "93.184.215.14")]
    public async Task AllowsPublicAddresses(string url, string address)
    {
        await Guard(address).CheckAsync(new Uri(url));
    }
}

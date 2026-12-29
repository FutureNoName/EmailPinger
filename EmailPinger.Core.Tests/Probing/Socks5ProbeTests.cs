using EmailPinger.Core.Analysis;
using EmailPinger.Core.Probing;
using EmailPinger.Core.Tests.Fakes;

namespace EmailPinger.Core.Tests.Probing;

public sealed class Socks5ProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProbesThroughProxyWithoutLocalDns()
    {
        await using var server = ScriptedMailServer.Smtp();
        await using var proxy = new FakeSocks5Proxy();

        ProbeResult result = await TestData.Probe().ProbeViaSocks5Async(TestData.Endpoint(port: server.Port), proxy.EndPoint, Ct);

        result.Status.ShouldBe(ProbeStatus.Ok, result.Error);
        result.Greeting.ShouldBe("220 fake.local ESMTP ready");
        result.DnsTime.ShouldBeNull();
        result.IpAddress.ShouldBeNull();
        proxy.Requests.ShouldBe(["127.0.0.1"]);
    }

    [Theory]
    [InlineData(5, ProbeStatus.ConnectionRefused)]
    [InlineData(4, ProbeStatus.NetworkError)]
    public async Task ProxyReplyIsTcpFailure(byte reply, ProbeStatus expected)
    {
        await using var proxy = new FakeSocks5Proxy(reply);

        ProbeResult result = await TestData.Probe().ProbeViaSocks5Async(TestData.Endpoint(host: "mail.example", port: 465), proxy.EndPoint, Ct);

        result.Status.ShouldBe(expected);
        result.Stage.ShouldBe(ProbeStage.Tcp);
        FailureClassification.Classify(result).ShouldBe(FailureClass.TcpIp);
        proxy.Requests.ShouldBe(["mail.example"]);
    }

    [Fact]
    public void RequestEncodesNameAndPort() =>
        Socks5.Request("ab", 465).ShouldBe([5, 1, 0, 3, 2, (byte)'a', (byte)'b', 1, 0xD1]);

    [Fact]
    public void RequestEncodesIpv4() =>
        Socks5.Request("10.0.0.1", 25).ShouldBe([5, 1, 0, 1, 10, 0, 0, 1, 0, 25]);
}

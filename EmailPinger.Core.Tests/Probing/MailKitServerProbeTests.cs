using System.Net;
using System.Net.Sockets;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using EmailPinger.Core.Tests.Fakes;

namespace EmailPinger.Core.Tests.Probing;

public sealed class MailKitServerProbeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Smtp_IsReachable_AndGreetingIsCaptured()
    {
        await using var server = ScriptedMailServer.Smtp();

        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(port: server.Port), Ct);

        result.Status.ShouldBe(ProbeStatus.Ok, result.Error);
        result.Greeting.ShouldBe("220 fake.local ESMTP ready");
        result.IpAddress.ShouldBe("127.0.0.1");
        result.ConnectTime.ShouldNotBeNull();
        result.TcpTime.ShouldNotBeNull();
        result.Stage.ShouldBe(ProbeStage.Complete);
        result.Elapsed.ShouldBeGreaterThanOrEqualTo(result.ConnectTime!.Value);
    }

    [Fact]
    public async Task Imap_IsReachable()
    {
        await using var server = ScriptedMailServer.Imap();

        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(port: server.Port, protocol: MailProtocol.Imap), Ct);

        result.Status.ShouldBe(ProbeStatus.Ok, result.Error);
        result.Greeting!.ShouldStartWith("* OK");
    }

    [Fact]
    public async Task Pop3_IsReachable()
    {
        await using var server = ScriptedMailServer.Pop3();

        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(port: server.Port, protocol: MailProtocol.Pop3), Ct);

        result.Status.ShouldBe(ProbeStatus.Ok, result.Error);
        result.Greeting!.ShouldStartWith("+OK");
    }

    [Fact]
    public async Task RejectingGreeting_IsProtocolError()
    {
        await using var server = ScriptedMailServer.Smtp("554 no service");

        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(port: server.Port), Ct);

        result.Status.ShouldBe(ProbeStatus.ProtocolError);
        result.SmtpStatusCode.ShouldBe(554);
    }

    [Fact]
    public async Task SilentServer_TimesOut()
    {
        await using var server = new ScriptedMailServer(greeting: null);

        ProbeResult result = await TestData.Probe(timeoutSeconds: 0.5).ProbeAsync(TestData.Endpoint(port: server.Port), Ct);

        result.Status.ShouldBe(ProbeStatus.Timeout);
        result.Stage.ShouldBe(ProbeStage.MailProtocol);
        result.TcpTime.ShouldNotBeNull();
        result.ConnectTime.ShouldBeNull();
        result.Elapsed.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public async Task Timeout_IsRetried()
    {
        await using var server = new ScriptedMailServer(greeting: null);

        ProbeResult result = await TestData.Probe(timeoutSeconds: 0.3, retries: 1).ProbeAsync(TestData.Endpoint(port: server.Port), Ct);

        result.Status.ShouldBe(ProbeStatus.Timeout);
        result.Attempts.ShouldBe(2);
    }

    [Fact]
    public async Task ClosedPort_IsConnectionRefused()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(port: port), Ct);

        result.Status.ShouldBe(ProbeStatus.ConnectionRefused);
        result.Stage.ShouldBe(ProbeStage.Tcp);
        result.TcpTime.ShouldBeNull();
    }

    [Fact]
    public async Task UnknownHost_IsDnsFailure()
    {
        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(host: "does-not-exist.invalid"),
            (_, _) => Task.FromException<IPAddress[]>(new SocketException((int)SocketError.HostNotFound)), null, Ct);

        result.Status.ShouldBe(ProbeStatus.DnsFailed);
        result.Stage.ShouldBe(ProbeStage.Dns);
        result.Attempts.ShouldBe(0);
    }

    [Fact]
    public async Task RequiredStartTlsWithoutAdvertisement_IsDistinguished()
    {
        await using var server = ScriptedMailServer.Smtp();
        ProbeResult result = await TestData.Probe().ProbeAsync(TestData.Endpoint(port: server.Port) with { Tls = TlsMode.StartTls }, Ct);
        result.StartTlsUnavailable.ShouldBeTrue();
        result.TcpTime.ShouldNotBeNull();
    }

    [Theory]
    [InlineData(TlsMode.None, MailKit.Security.SecureSocketOptions.None)]
    [InlineData(TlsMode.Implicit, MailKit.Security.SecureSocketOptions.SslOnConnect)]
    [InlineData(TlsMode.StartTls, MailKit.Security.SecureSocketOptions.StartTls)]
    public void TlsMode_MapsToMailKitOptions(TlsMode mode, MailKit.Security.SecureSocketOptions expected) =>
        MailKitServerProbe.ToSocketOptions(mode).ShouldBe(expected);

    [Fact]
    public void Classify_MapsCertificateProblemToTlsFailed()
    {
        var (status, message) = MailKitServerProbe.Classify(
            new MailKit.Security.SslHandshakeException("handshake"), "RemoteCertificateChainErrors");

        status.ShouldBe(ProbeStatus.TlsFailed);
        message.ShouldContain("RemoteCertificateChainErrors");
    }

    [Fact]
    public void Classify_MapsPollyTimeout()
    {
        MailKitServerProbe.Classify(new Polly.Timeout.TimeoutRejectedException()).Status.ShouldBe(ProbeStatus.Timeout);
    }
}

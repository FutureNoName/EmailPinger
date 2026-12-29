using EmailPinger.Core.Analysis;
using EmailPinger.Core.Probing;

namespace EmailPinger.Core.Tests.Analysis;

public sealed class FailureClassificationTests
{
    private static ProbeResult Result(ProbeStatus status, ProbeStage stage) =>
        new(TestData.Endpoint(), status) { Stage = stage };

    [Theory]
    [InlineData(ProbeStatus.DnsFailed, ProbeStage.Dns, FailureClass.Dns, "dns")]
    [InlineData(ProbeStatus.ConnectionRefused, ProbeStage.Tcp, FailureClass.TcpIp, "tcp_ip")]
    [InlineData(ProbeStatus.Timeout, ProbeStage.TlsOrGreeting, FailureClass.Tls, "http-failure")]
    [InlineData(ProbeStatus.TlsFailed, ProbeStage.Tls, FailureClass.Tls, "http-failure")]
    [InlineData(ProbeStatus.ProtocolError, ProbeStage.MailProtocol, FailureClass.MailProtocol, "http-failure")]
    [InlineData(ProbeStatus.NetworkError, ProbeStage.StartTlsOrMailProtocol, FailureClass.MailProtocol, "http-failure")]
    [InlineData(ProbeStatus.Ok, ProbeStage.Complete, FailureClass.None, "false")]
    public void ClassifiesByFailedStage(ProbeStatus status, ProbeStage stage, FailureClass expected, string ooni)
    {
        FailureClass failure = FailureClassification.Classify(Result(status, stage));

        failure.ShouldBe(expected);
        failure.ToOoni().ShouldBe(ooni);
    }

    [Fact]
    public void FailureOnlyOnTargetIsBlocking()
    {
        BlockingVerdict verdict = FailureClassification.Compare(
            [Result(ProbeStatus.Timeout, ProbeStage.TlsOrGreeting), Result(ProbeStatus.ConnectionRefused, ProbeStage.Tcp),
             Result(ProbeStatus.Timeout, ProbeStage.TlsOrGreeting)],
            [Result(ProbeStatus.Ok, ProbeStage.Complete)]);

        verdict.ShouldBe(new BlockingVerdict(FailureClass.Tls, false));
    }

    [Fact]
    public void FailureOnBothIsExpectedFailure() =>
        FailureClassification.Compare([Result(ProbeStatus.Timeout, ProbeStage.Tcp)], [Result(ProbeStatus.Timeout, ProbeStage.Tcp)])
            .ShouldBe(new BlockingVerdict(FailureClass.None, false));

    [Fact]
    public void WorkingTargetIsAccessibleWithoutControl() =>
        FailureClassification.Compare([Result(ProbeStatus.Ok, ProbeStage.Complete)], [])
            .ShouldBe(new BlockingVerdict(FailureClass.None, true));

    [Fact]
    public void FailureWithoutOrWithMixedControlIsUndecided()
    {
        ProbeResult[] failed = [Result(ProbeStatus.Timeout, ProbeStage.Tcp)];

        FailureClassification.Compare(failed, []).ShouldBe(new BlockingVerdict(null, null));
        FailureClassification.Compare(failed, [Result(ProbeStatus.Ok, ProbeStage.Complete), Result(ProbeStatus.Timeout, ProbeStage.Tcp)])
            .ShouldBe(new BlockingVerdict(null, null));
    }
}

using DnsClient;
using EmailPinger.Core.Analysis;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;

namespace EmailPinger.Core.Tests.Analysis;

public sealed class DiagnosisTests
{
    [Fact]
    public void SameDnsNameWithDifferentAnswers_RanksDnsFirstButRetainsAlternative()
    {
        MailServerEndpoint endpoint = TestData.Endpoint(host: "mail.test");
        var target = new ProbeResult(endpoint, ProbeStatus.ConnectionRefused)
        {
            Stage = ProbeStage.Tcp,
            ResolvedAddresses = ["127.0.0.2"],
        };
        var control = new ProbeResult(endpoint, ProbeStatus.Ok)
        {
            Stage = ProbeStage.Complete,
            ResolvedAddresses = ["127.0.0.1"],
        };
        IReadOnlyList<Hypothesis> result = Diagnosis.Rank([target], [control]);
        result[0].Cause.ShouldBe("Same-name DNS answer divergence");
        result[0].Alternative.ShouldContain("Split DNS");
        result[1].Cause.ShouldBe("TCP connection refused");
    }

    [Fact]
    public void TimingOutAfterTcp_IsNotClassifiedAsIpBlocking()
    {
        var result = new ProbeResult(TestData.Endpoint(), ProbeStatus.Timeout)
        {
            Stage = ProbeStage.MailProtocol,
            TcpTime = TimeSpan.FromMilliseconds(1),
        };
        Hypothesis hypothesis = Diagnosis.Rank([result], []).ShouldHaveSingleItem();
        hypothesis.Cause.ShouldBe("Mail session stalled after TCP");
        hypothesis.Alternative.ShouldContain("unresponsive service");
    }

    [Fact]
    public void SmallTimingDifferenceDoesNotSignalSlowdown()
    {
        MailServerEndpoint endpoint = TestData.Endpoint();
        var target = new ProbeResult(endpoint, ProbeStatus.Ok, ConnectTime: TimeSpan.FromMilliseconds(15));
        var control = new ProbeResult(endpoint, ProbeStatus.Ok, ConnectTime: TimeSpan.FromMilliseconds(5));
        Diagnosis.Rank([target, target, target], [control, control, control])
            .ShouldHaveSingleItem().Cause.ShouldBe("No anomaly observed");
    }

    [Fact]
    public void NxDomainAndTimeoutRemainDistinct()
    {
        MailServerEndpoint endpoint = TestData.Endpoint(host: "mail.test");
        var missing = new ProbeResult(endpoint, ProbeStatus.DnsFailed)
        {
            Stage = ProbeStage.Dns,
            DnsResponse = DnsResponseCode.NotExistentDomain,
        };
        var timeout = new ProbeResult(endpoint, ProbeStatus.Timeout) { Stage = ProbeStage.Dns };
        Diagnosis.Rank([missing, timeout], []).Select(item => item.Cause)
            .ShouldBe(["DNS returned NXDOMAIN", "DNS query timeout"]);
    }

    [Fact]
    public void AddressRotationWithSharedAnswersIsNotDivergence()
    {
        MailServerEndpoint endpoint = TestData.Endpoint(host: "mail.test");
        var first = new ProbeResult(endpoint, ProbeStatus.Ok) { ResolvedAddresses = ["127.0.0.1"] };
        ProbeResult second = first with { ResolvedAddresses = ["127.0.0.2"] };
        Diagnosis.Rank([first, second], [second, first]).ShouldHaveSingleItem().Cause.ShouldBe("No anomaly observed");
    }
}

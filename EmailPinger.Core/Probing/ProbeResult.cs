using DnsClient;
using EmailPinger.Core.Configuration;

namespace EmailPinger.Core.Probing;

/// <summary>Result of a reachability check.</summary>
public sealed record ProbeResult(
    MailServerEndpoint Server,
    ProbeStatus Status,
    string? IpAddress = null,
    TimeSpan? DnsTime = null,
    TimeSpan? ConnectTime = null,
    string? Greeting = null,
    string? TlsInfo = null,
    string? Error = null,
    int Attempts = 1)
{
    public bool IsReachable => Status == ProbeStatus.Ok;

    public ProbeStage Stage { get; init; }

    public TimeSpan Elapsed { get; init; }

    public TimeSpan? TcpTime { get; init; }

    public string? CertificateProblem { get; init; }

    public string? NegotiatedTls { get; init; }

    public System.Net.Sockets.SocketError? SocketError { get; init; }

    public int? SmtpStatusCode { get; init; }

    public bool StartTlsUnavailable { get; init; }

    public DnsResponseCode? DnsResponse { get; init; }

    public IReadOnlyList<string> ResolvedAddresses { get; init; } = [];
}

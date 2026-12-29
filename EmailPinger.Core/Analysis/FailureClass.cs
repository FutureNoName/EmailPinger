namespace EmailPinger.Core.Analysis;

/// <summary>
/// Step at which a probe failed, in the categories OONI uses for blocking (dns, tcp_ip, TLS/application).
/// OONI's Web Connectivity reports TLS and HTTP interference together as "http-failure"; for mail the
/// two are kept apart (<see cref="Tls"/>, <see cref="MailProtocol"/>), <see cref="FailureClassification.ToOoni"/> joins them.
/// </summary>
public enum FailureClass
{
    None,
    Dns,
    TcpIp,
    Tls,
    MailProtocol,
}

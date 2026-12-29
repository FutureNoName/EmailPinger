namespace EmailPinger.Core.Probing;

public enum ProbeStage
{
    Dns,
    Tcp,
    Tls,
    TlsOrGreeting,
    StartTlsOrMailProtocol,
    MailProtocol,
    Close,
    Complete,
}

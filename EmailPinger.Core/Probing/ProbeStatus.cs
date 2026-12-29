namespace EmailPinger.Core.Probing;

public enum ProbeStatus
{
    Ok,
    DnsFailed,
    Timeout,
    ConnectionRefused,
    NetworkError,
    TlsFailed,
    ProtocolError,
    Error,
}

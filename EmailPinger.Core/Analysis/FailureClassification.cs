using EmailPinger.Core.Probing;

namespace EmailPinger.Core.Analysis;

public static class FailureClassification
{
    public static FailureClass Classify(ProbeResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsReachable)
        {
            return FailureClass.None;
        }

        return result.Stage switch
        {
            ProbeStage.Dns => FailureClass.Dns,
            ProbeStage.Tcp => FailureClass.TcpIp,
            // Implicit TLS: the client's first bytes are the ClientHello, so a reset or silence here hits the handshake.
            ProbeStage.Tls or ProbeStage.TlsOrGreeting => FailureClass.Tls,
            _ => FailureClass.MailProtocol,
        };
    }

    /// <summary>OONI's names: dns, tcp_ip, http-failure (TLS or application), or "false" for no failure.</summary>
    public static string ToOoni(this FailureClass failure) => failure switch
    {
        FailureClass.None => "false",
        FailureClass.Dns => "dns",
        FailureClass.TcpIp => "tcp_ip",
        _ => "http-failure",
    };

    public static BlockingVerdict Compare(IReadOnlyList<ProbeResult> target, IReadOnlyList<ProbeResult> control)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(control);
        if (target.Count == 0)
        {
            return new(null, null);
        }

        if (target.All(r => r.IsReachable))
        {
            return new(FailureClass.None, true);
        }

        if (control.Count == 0 || (control.Any(r => r.IsReachable) && !control.All(r => r.IsReachable)))
        {
            return new(null, null);
        }

        if (!control.All(r => r.IsReachable))
        {
            return new(FailureClass.None, false);
        }

        FailureClass dominant = target.Where(r => !r.IsReachable).GroupBy(Classify)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        return new(dominant, false);
    }
}

using EmailPinger.Core.Configuration;

namespace EmailPinger.Core.Probing;

/// <summary>Checks whether a single mail server is reachable.</summary>
public interface IMailServerProbe
{
    Task<ProbeResult> ProbeAsync(MailServerEndpoint server, CancellationToken cancellationToken = default);
}

using EmailPinger.Core.Configuration;

namespace EmailPinger.Core.MxLookup;

/// <summary>Finds the incoming mail servers (MX) of a domain.</summary>
public interface IMxResolver
{
    Task<IReadOnlyList<MailServerEndpoint>> ResolveAsync(MxDomain domain, CancellationToken cancellationToken = default);
}

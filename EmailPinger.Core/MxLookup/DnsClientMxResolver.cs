using DnsClient;
using EmailPinger.Core.Configuration;

namespace EmailPinger.Core.MxLookup;

/// <summary>MX lookup with the DnsClient.NET library.</summary>
public sealed class DnsClientMxResolver(ILookupClient lookupClient) : IMxResolver
{
    /// <summary>SMTP port for incoming mail between servers.</summary>
    public const int SmtpRelayPort = 25;

    public async Task<IReadOnlyList<MailServerEndpoint>> ResolveAsync(MxDomain domain, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(domain);

        IDnsQueryResponse response = await lookupClient
            .QueryAsync(domain.Domain, QueryType.MX, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (response.HasError)
        {
            throw new DnsResponseException(response.ErrorMessage);
        }

        return [.. response.Answers.MxRecords()
            .OrderBy(mx => mx.Preference)
            .Select(mx => new MailServerEndpoint
            {
                Country = domain.Country,
                Provider = $"{domain.Provider} (MX {mx.Preference})",
                Host = mx.Exchange.Value.TrimEnd('.'),
                Port = SmtpRelayPort,
                Protocol = MailProtocol.Smtp,
                Tls = TlsMode.None,
            })];
    }
}

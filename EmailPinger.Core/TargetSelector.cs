using EmailPinger.Core.Configuration;
using EmailPinger.Core.MxLookup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EmailPinger.Core;

/// <summary>Collects the servers to check from the configuration and, optionally, from MX lookups.</summary>
public sealed partial class TargetSelector(
    IOptions<PingerSettings> settings,
    IMxResolver mxResolver,
    ILogger<TargetSelector> logger)
{
    public async Task<IReadOnlyList<MailServerEndpoint>> SelectAsync(
        IReadOnlyCollection<string> countries,
        bool includeMx,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(countries);
        ArgumentNullException.ThrowIfNull(settings);

        var targets = settings.Value.Servers.Where(s => Matches(s.Country, countries)).ToList();

        if (includeMx)
        {
            foreach (MxDomain domain in settings.Value.MxDomains.Where(d => Matches(d.Country, countries)))
            {
                try
                {
                    targets.AddRange(await mxResolver.ResolveAsync(domain, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogMxLookupFailed(domain.Domain, ex.Message);
                }
            }
        }

        return [.. targets.DistinctBy(t => (t.Host.ToUpperInvariant(), t.Port))];
    }

    private static bool Matches(string country, IReadOnlyCollection<string> filter) =>
        filter.Count == 0 || filter.Contains(country, StringComparer.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MX lookup for {Domain} failed: {Reason}")]
    private partial void LogMxLookupFailed(string domain, string reason);
}

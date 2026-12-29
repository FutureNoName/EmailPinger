using EmailPinger.Core.Configuration;
using Microsoft.Extensions.Options;

namespace EmailPinger.Core.Probing;

/// <summary>Runs checks in parallel up to a limit; results keep the order of the input.</summary>
public sealed class ProbeRunner(IMailServerProbe probe, IOptions<PingerSettings> settings)
{
    public async Task<IReadOnlyList<ProbeResult>> RunAsync(
        IReadOnlyList<MailServerEndpoint> servers,
        IProgress<ProbeResult>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentNullException.ThrowIfNull(settings);

        var results = new ProbeResult[servers.Count];
        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = settings.Value.MaxParallelism,
            CancellationToken = cancellationToken,
        };

        await Parallel.ForAsync(0, servers.Count, options, async (i, ct) =>
        {
            results[i] = await probe.ProbeAsync(servers[i], ct).ConfigureAwait(false);
            progress?.Report(results[i]);
        }).ConfigureAwait(false);

        return results;
    }
}

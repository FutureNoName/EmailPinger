using System.Net.Sockets;
using DnsClient;
using EmailPinger.Core.Probing;

namespace EmailPinger.Core.Analysis;

/// <summary>Ranks observations by specificity, then consistency. Ranks are not probabilities.</summary>
public static class Diagnosis
{
    public static IReadOnlyList<Hypothesis> Rank(IReadOnlyList<ProbeResult> target, IReadOnlyList<ProbeResult> control)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(control);
        var candidates = new List<(Hypothesis Item, int Rank, int Count)>();
        var controlGood = control.Count > 0 && control.All(result => result.IsReachable);
        var good = target.Count(result => result.IsReachable);
        if (good > 0 && good < target.Count)
        {
            Add("Intermittent reachability", FormattableString.Invariant($"{good}/{target.Count} target samples completed."),
                "Transient congestion, server load or rate limiting can do this.", 3, target.Count);
        }

        if (target.Count > 0 && control.Count > 0 &&
            string.Equals(target[0].Server.Host, control[0].Server.Host, StringComparison.OrdinalIgnoreCase))
        {
            var targetAddresses = target.SelectMany(sample => sample.ResolvedAddresses).ToHashSet(StringComparer.Ordinal);
            var controlAddresses = control.SelectMany(sample => sample.ResolvedAddresses).ToHashSet(StringComparer.Ordinal);
            if (targetAddresses.Count > 0 && controlAddresses.Count > 0 && !targetAddresses.Overlaps(controlAddresses))
            {
                Add("Same-name DNS answer divergence", "The observed target and control address sets for the same name did not overlap.",
                    "Split DNS, CDN/geographic selection, cache state or address rotation; verify with authoritative or independently trusted evidence.",
                    6, target.Count(sample => sample.ResolvedAddresses.Count > 0));
            }
        }

        var targetTls = target.Where(r => r.IsReachable).Select(r => r.NegotiatedTls).Distinct(StringComparer.Ordinal).ToArray();
        var controlTls = control.Where(r => r.IsReachable).Select(r => r.NegotiatedTls).Distinct(StringComparer.Ordinal).ToArray();
        if (controlGood && good == target.Count && targetTls is [string targetVersion] && controlTls is [string controlVersion]
            && !string.Equals(targetVersion, controlVersion, StringComparison.Ordinal))
        {
            Add("Different negotiated TLS versions", $"Target: {targetVersion}; control: {controlVersion}.",
                "Endpoint policy or server differences can explain this. It does not show that a downgrade attack happened.", 5, good);
        }

        foreach (IGrouping<string, ProbeResult> group in target.Where(result => !result.IsReachable).GroupBy(Key))
        {
            ProbeResult failure = group.First();
            var (cause, reason, alternative, rank) = Explain(failure);
            var support = FormattableString.Invariant($"{group.Count()}/{target.Count} samples. ");
            Add(cause, support + reason, alternative, rank, group.Count());
        }

        if (target.Count >= 3 && good == target.Count && controlGood && control.Count >= 3)
        {
            var testMs = Median(target.Select(result => result.ConnectTime?.TotalMilliseconds ?? result.Elapsed.TotalMilliseconds));
            var baseMs = Median(control.Select(result => result.ConnectTime?.TotalMilliseconds ?? result.Elapsed.TotalMilliseconds));
            if (testMs - baseMs >= 100 && testMs >= 2 * baseMs)
            {
                Add("Repeatable setup slowdown", FormattableString.Invariant($"Median setup: target {testMs:0.0} ms, control {baseMs:0.0} ms."),
                    "Server processing, load, latency and packet loss are plausible. This is not a throughput or throttling measurement.", 2, target.Count);
            }
        }

        if (candidates.Count == 0)
        {
            Add("No anomaly observed", "No supported anomaly in the target samples.", "Selective, intermittent or later-stage interference can still exist.", 0, target.Count);
        }

        return [.. candidates.OrderByDescending(c => c.Rank).ThenByDescending(c => c.Count)
            .ThenBy(c => c.Item.Cause, StringComparer.Ordinal).Select(c => c.Item)];

        void Add(string cause, string reason, string alternative, int rank, int count) =>
            candidates.Add((new Hypothesis(cause, reason, alternative), rank, count));
    }

    private static string Key(ProbeResult result) => Explain(result).Cause;

    private static (string Cause, string Evidence, string Alternative, int Rank) Explain(ProbeResult r) => r switch
    {
        { Stage: ProbeStage.Dns, Status: ProbeStatus.Timeout } =>
            ("DNS query timeout", "Name resolution did not complete; TCP/TLS were not reached.", "Resolver outage, packet loss or DNS-path filtering.", 4),
        { Stage: ProbeStage.Dns, DnsResponse: DnsResponseCode.NotExistentDomain } =>
            ("DNS returned NXDOMAIN", "The selected resolver reported that the name does not exist.", "Missing name, negative cache, resolver policy or a substituted DNS response.", 6),
        { Stage: ProbeStage.Dns, DnsResponse: DnsResponseCode.Refused or DnsResponseCode.ServerFailure } =>
            ("Resolver returned an error", $"The resolver explicitly replied with {r.DnsResponse}.", "Resolver permissions, upstream failure or local DNS policy.", 5),
        { Stage: ProbeStage.Dns } =>
            ("DNS lookup failed", "No usable address; TCP/TLS were not reached.", "Missing record, resolver policy, bad hostname or DNS interference.", 4),
        { StartTlsUnavailable: true } =>
            ("STARTTLS unavailable", "The client required STARTTLS, but the service did not offer it.",
             "Server configuration, wrong port or STARTTLS stripping; this result cannot distinguish them.", 6),
        { CertificateProblem: not null } =>
            ("TLS certificate rejected", "The certificate failed validation against the configured trust policy.",
             "Expiry, name mismatch, trust or certificate changes, or interception; inspect the certificate evidence.", 6),
        { SmtpStatusCode: >= 400 and <= 599 } =>
            ("SMTP rejection", "The peer returned an explicit SMTP status code.",
             "Ordinary server/access policy, maintenance, anti-abuse limits or deliberately restrictive policy.", 6),
        { Stage: ProbeStage.Tcp, Status: ProbeStatus.ConnectionRefused } =>
            ("TCP connection refused", "A refusal was reported before a mail session began.",
             "No listening service, host firewall or an on-path reject.", 5),
        { Stage: ProbeStage.Tcp, SocketError: SocketError.NetworkUnreachable or SocketError.HostUnreachable } =>
            ("Network or host unreachable", "The socket reported a reachability error before mail setup.",
             "Local route failure, target outage or an explicit network-layer rejection.", 5),
        { SocketError: SocketError.ConnectionReset or SocketError.ConnectionAborted } =>
            ("TCP session reset or aborted", "The OS reported an abrupt termination.",
             "The endpoint, an ordinary firewall or an on-path device can cause it.", 5),
        { Stage: ProbeStage.Tcp, Status: ProbeStatus.Timeout } =>
            ("TCP establishment timeout", "No connection was established within the deadline.",
             "Silent IP/port filtering, routing loss, an offline target or severe congestion.", 4),
        { Stage: ProbeStage.Tls } =>
            ("TLS negotiation failure", "TCP connected, but TLS negotiation failed.",
             "Wrong TLS mode, incompatible configuration, server policy or path interference. This does not establish SNI filtering.", 4),
        { Stage: ProbeStage.TlsOrGreeting or ProbeStage.StartTlsOrMailProtocol, Status: ProbeStatus.Timeout } =>
            ("TLS or mail setup timeout", "TCP connected; the available evidence cannot isolate TLS from application setup.",
             "TLS disruption, a stalled server, or transport loss after connecting.", 4),
        { Stage: ProbeStage.MailProtocol, Status: ProbeStatus.Timeout } =>
            ("Mail session stalled after TCP", "TCP connected, but the greeting or protocol exchange did not complete.",
             "An unresponsive service, overload, lost traffic or selective interference after TCP.", 4),
        { Stage: ProbeStage.Close } =>
            ("Mail session close failed", "The session opened successfully; only its final close failed.",
             "Server shutdown behavior or a late connection interruption.", 3),
        _ => ("Unclassified connection failure", $"Unsuccessful in phase {r.Stage}.",
            "More evidence or a matched control is needed.", 1),
    };

    private static double Median(IEnumerable<double> values)
    {
        var ordered = values.Order().ToArray();
        return (ordered[(ordered.Length - 1) / 2] + ordered[ordered.Length / 2]) / 2;
    }
}

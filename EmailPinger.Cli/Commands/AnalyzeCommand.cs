using System.CommandLine;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DnsClient;
using EmailPinger.Core.Analysis;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Spectre.Console;

namespace EmailPinger.Cli.Commands;

internal static class AnalyzeCommand
{
    public static Command Create()
    {
        var host = new Option<string>("--host") { Required = true, Description = "Target hostname or IP." };
        var port = new Option<int>("--port") { Required = true, Description = "Target mail-service TCP port." };
        var controlHost = new Option<string?>("--control-host") { Description = "Matched comparison endpoint; defaults to target host if another control option is set." };
        var controlPort = new Option<int?>("--control-port") { Description = "Control TCP port; defaults to target port." };
        var dns = new Option<string?>("--dns") { Description = "Target DNS resolver IP:port (optional; default OS resolver)." };
        var controlDns = new Option<string?>("--control-dns") { Description = "Control DNS resolver IP:port (defaults to --dns, then the OS resolver)." };
        Option<TlsMode> tls = OptionFor("--tls", TlsMode.None, "None, Implicit or StartTls.");
        Option<MailProtocol> protocol = OptionFor("--protocol", MailProtocol.Smtp, "Smtp, Imap or Pop3.");
        Option<int> samples = OptionFor("--samples", 3, "Sequential samples per path (1–10).");
        Option<int> budget = OptionFor("--timeout-ms", 2000, "Deadline in ms for DNS and separately for each mail attempt.");
        var pin = new Option<FileInfo?>("--pin") { Description = "Optional exact PEM certificate pin for both paths; names and dates still checked." };
        var command = new Command("analyze", "Rank explanations for mail reachability observations. No login, mail send or lab state.")
        {
            host, port, controlHost, controlPort, dns, controlDns, tls, protocol, samples, budget, pin,
        };
        command.SetAction(async (args, cancellation) =>
        {
            try
            {
                var name = args.GetValue(host)!;
                var targetPort = args.GetValue(port);
                var otherName = args.GetValue(controlHost) ?? name;
                var otherPort = args.GetValue(controlPort) ?? targetPort;
                var count = args.GetValue(samples);
                var timeoutMs = args.GetValue(budget);
                if (targetPort is < 1 or > 65535 || otherPort is < 1 or > 65535 || count is < 1 or > 10 ||
                    timeoutMs is < 100 or > 30000 || Uri.CheckHostName(name) == UriHostNameType.Unknown ||
                    Uri.CheckHostName(otherName) == UriHostNameType.Unknown)
                {
                    throw new ArgumentException("Invalid host, port, sample count or timeout.");
                }

                var hasControl = args.GetValue(controlHost) is not null || args.GetValue(controlPort) is not null ||
                    args.GetValue(controlDns) is not null;
                Func<string, CancellationToken, Task<IPAddress[]>> testResolver = Resolver(args.GetValue(dns), timeoutMs);
                Func<string, CancellationToken, Task<IPAddress[]>> referenceResolver = Resolver(args.GetValue(controlDns) ?? args.GetValue(dns), timeoutMs);
                using X509Certificate2? cert = args.GetValue(pin) is { } file ? X509Certificate2.CreateFromPem(await File.ReadAllTextAsync(file.FullName, cancellation).ConfigureAwait(false)) : null;
                var probe = new MailKitServerProbe(new MailKitClientFactory(),
                    Options.Create(new PingerSettings { Retries = 0, TimeoutSeconds = timeoutMs / 1000.0 }),
                    NullLogger<MailKitServerProbe>.Instance);
                MailServerEndpoint target = Endpoint(name, targetPort, "Target");
                MailServerEndpoint control = Endpoint(otherName, otherPort, "Control");
                var targetResults = new List<ProbeResult>();
                var referenceResults = new List<ProbeResult>();
                for (var i = 0; i < count; i++)
                {
                    // Alternate the order so initial process warm-up is not assigned to one path only.
                    if (hasControl && i % 2 == 0)
                    {
                        await ReadControlAsync().ConfigureAwait(false);
                    }

                    targetResults.Add(await probe.ProbeAsync(target, testResolver, cert, cancellation).ConfigureAwait(false));
                    if (hasControl && i % 2 != 0)
                    {
                        await ReadControlAsync().ConfigureAwait(false);
                    }

                    if (i + 1 < count)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(250), cancellation).ConfigureAwait(false);
                    }
                }

                Render(targetResults, referenceResults);
                return targetResults.Concat(referenceResults).All(r => r.IsReachable) ? ExitCodes.AllReachable : ExitCodes.SomeUnreachable;

                async Task ReadControlAsync() =>
                    referenceResults.Add(await probe.ProbeAsync(control, referenceResolver, cert, cancellation).ConfigureAwait(false));

                MailServerEndpoint Endpoint(string address, int servicePort, string provider) => new()
                {
                    Host = address,
                    Port = servicePort,
                    Provider = provider,
                    Country = "ZZ",
                    Tls = args.GetValue(tls),
                    Protocol = args.GetValue(protocol),
                };
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return ExitCodes.Cancelled;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or CryptographicException)
            {
                await Console.Error.WriteLineAsync($"Analyze: {ex.Message}").ConfigureAwait(false);
                return ExitCodes.ConfigurationError;
            }
        });
        return command;
    }

    private static Func<string, CancellationToken, Task<IPAddress[]>> Resolver(string? address, int timeoutMs)
    {
        if (address is null)
        {
            return static (host, ct) => Dns.GetHostAddressesAsync(host, ct);
        }

        if (!IPEndPoint.TryParse(address, out IPEndPoint? resolver) || resolver.Port is < 1 or > 65535)
        {
            throw new ArgumentException("DNS resolver must be an IP and port, e.g. 127.0.0.1:25254.");
        }

        // Explicit observers use A records so their answer sets can be compared like for like.
        var dns = new LookupClient(new LookupClientOptions(resolver)
        {
            UseCache = false,
            Retries = 0,
            ThrowDnsErrors = true,
            Timeout = TimeSpan.FromMilliseconds(timeoutMs),
        });
        return async (host, ct) => [.. (await dns.QueryAsync(host, QueryType.A, cancellationToken: ct).ConfigureAwait(false))
            .Answers.ARecords().Select(answer => answer.Address)];
    }

    private static void Render(List<ProbeResult> target, List<ProbeResult> control)
    {
        Table table = new Table().AddColumns("Path / sample", "Result", "Phase", "Total", "DNS", "TCP", "Setup", "TLS");
        foreach (var (label, results) in new[] { ("Target", target), ("Control", control) })
        {
            for (var i = 0; i < results.Count; i++)
            {
                ProbeResult r = results[i];
                table.AddRow(FormattableString.Invariant($"{label} {i + 1}"), ResultLabel(r.Status), PhaseLabel(r.Stage),
                    Ms(r.Elapsed), Ms(r.DnsTime), Ms(r.TcpTime), Ms(r.ConnectTime), r.NegotiatedTls ?? "-");
            }
        }

        AnsiConsole.Write(table);
        foreach (var (label, results) in new[] { ("Target", target), ("Control", control) })
        {
            if (results.Count == 0)
            {
                continue;
            }

            IEnumerable<string> answerSets = results.Select(r => r.ResolvedAddresses.Count == 0 ? "(no address)" : string.Join(", ", r.ResolvedAddresses))
                .Distinct(StringComparer.Ordinal);
            IEnumerable<string?> details = results.Where(r => !r.IsReachable).Select(r => r.Error).Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal);
            AnsiConsole.WriteLine($"{label} addresses: {string.Join(" | ", answerSets)}");
            foreach (var detail in details)
            {
                AnsiConsole.WriteLine($"  {detail}");
            }
        }

        AnsiConsole.MarkupLine("[bold]Summary: ranked explanations, not probabilities[/]");
        AnsiConsole.WriteLine(control.Count == 0 ? "No control was measured; causes cannot be isolated to the path."
            : control.All(r => r.IsReachable) ? "Control completed. A difference is not proof of censorship."
            : "Control did not complete consistently; no reliable path-specific conclusion.");
        var rank = 0;
        foreach (Hypothesis hypothesis in Diagnosis.Rank(target, control))
        {
            AnsiConsole.WriteLine(FormattableString.Invariant($"{++rank}. {hypothesis.Cause}: {hypothesis.Evidence}"));
            AnsiConsole.WriteLine($"   Also consider: {hypothesis.Alternative}");
        }
    }

    private static string ResultLabel(ProbeStatus status) => status switch
    {
        ProbeStatus.DnsFailed => "DNS error",
        ProbeStatus.ConnectionRefused => "Refused",
        ProbeStatus.NetworkError => "Net error",
        ProbeStatus.TlsFailed => "TLS error",
        ProbeStatus.ProtocolError => "Protocol",
        _ => status.ToString(),
    };

    private static string PhaseLabel(ProbeStage stage) => stage switch
    {
        ProbeStage.MailProtocol => "Mail",
        ProbeStage.TlsOrGreeting => "TLS/mail",
        ProbeStage.StartTlsOrMailProtocol => "Upgrade",
        _ => stage.ToString(),
    };

    private static string Ms(TimeSpan? time) => time is { } t ? FormattableString.Invariant($"{t.TotalMilliseconds:0.0} ms") : "-";

    private static Option<T> OptionFor<T>(string name, T value, string description) =>
        new(name) { Description = description, DefaultValueFactory = _ => value };
}

using System.Globalization;
using EmailPinger.Core.MxLookup;
using EmailPinger.Core.Probing;
using Spectre.Console;

namespace EmailPinger.Cli.Reporting;

/// <summary>Formats results as a compact table per country plus a list of details (Spectre.Console).</summary>
internal static class ConsoleReporter
{
    public static void Render(IAnsiConsole console, IReadOnlyList<ProbeResult> results, bool verbose)
    {
        foreach (IGrouping<string, ProbeResult> group in results.GroupBy(r => r.Server.Country).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var ordered = group
                .OrderBy(r => r.Server.Provider, StringComparer.Ordinal)
                .ThenBy(r => r.Server.Port)
                .ToList();

            Table table = new Table()
                .Title($"[bold]{Markup.Escape(group.Key)}[/]")
                .Border(TableBorder.Rounded)
                .AddColumn(new TableColumn("Status").NoWrap())
                .AddColumn(new TableColumn("Provider").NoWrap())
                .AddColumn(new TableColumn("Endpoint").NoWrap())
                .AddColumn(new TableColumn("IP").NoWrap())
                .AddColumn(new TableColumn("Total time").RightAligned().NoWrap());

            foreach (ProbeResult r in ordered)
            {
                table.AddRow(
                    new Markup(r.IsReachable ? "[green]OK[/]" : $"[red]{r.Status}[/]"),
                    new Text(r.Server.Provider),
                    new Text($"{r.Server.Protocol} {r.Server.Host}:{r.Server.Port}"),
                    new Text(r.IpAddress ?? "–"),
                    new Text(FormatTime(r.Elapsed)));
            }

            console.Write(table);
            RenderDetails(console, ordered, verbose);
            console.WriteLine();
        }

        var ok = results.Count(r => r.IsReachable);
        var color = ok == results.Count ? "green" : "yellow";
        console.MarkupLineInterpolated($"[{color}]Result: {ok}/{results.Count} reachable[/]");

        if (results.Any(r => r.Server.Port == DnsClientMxResolver.SmtpRelayPort && r.Status == ProbeStatus.Timeout))
        {
            console.MarkupLine("[grey]Note: many internet providers block outgoing port 25, so timeouts there often have a local cause.[/]");
        }
    }

    private static void RenderDetails(IAnsiConsole console, IReadOnlyList<ProbeResult> results, bool verbose)
    {
        foreach (ProbeResult r in results)
        {
            var endpoint = $"{r.Server.Host}:{r.Server.Port}";
            if (!r.IsReachable)
            {
                console.MarkupLineInterpolated($"  [red]✗[/] {endpoint}: {r.Error} [grey](phase: {r.Stage}; attempts: {r.Attempts})[/]");
            }
            else if (verbose)
            {
                console.MarkupLineInterpolated($"  [green]✓[/] {endpoint}");
                if (!string.IsNullOrEmpty(r.Greeting))
                {
                    console.MarkupLineInterpolated($"      [grey]Banner:[/] {r.Greeting}");
                }

                if (!string.IsNullOrEmpty(r.TlsInfo))
                {
                    console.MarkupLineInterpolated($"      [grey]TLS:[/]    {r.TlsInfo}");
                }
            }

            if (verbose)
            {
                console.MarkupLineInterpolated($"      [grey]DNS:[/] {FormatTime(r.DnsTime)} [grey]TCP:[/] {FormatTime(r.TcpTime)} [grey]Setup (incl. TCP):[/] {FormatTime(r.ConnectTime)}");
            }
        }
    }

    private static string FormatTime(TimeSpan? time) =>
        time is { } value ? string.Create(CultureInfo.CurrentCulture, $"{value.TotalMilliseconds:0.0} ms") : "–";
}

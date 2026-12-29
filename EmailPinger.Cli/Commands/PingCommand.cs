using System.CommandLine;
using System.Globalization;
using EmailPinger.Cli.Reporting;
using EmailPinger.Core;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Spectre.Console;

namespace EmailPinger.Cli.Commands;

/// <summary>Defines the command line (System.CommandLine) and runs the check.</summary>
internal static class PingCommand
{
    private static readonly Option<string[]> s_countryOption = new("--country", "-c")
    {
        Description = "Check only these countries, e.g. FR,RU (default: all).",
        AllowMultipleArgumentsPerToken = true,
    };

    private static readonly Option<bool> s_mxOption = new("--mx")
    {
        Description = "Also look up MX servers (port 25) via DNS and check them.",
    };

    private static readonly Option<double?> s_timeoutOption = new("--timeout", "-t")
    {
        Description = "Timeout per connection attempt in seconds.",
    };

    private static readonly Option<int?> s_parallelOption = new("--parallel", "-p")
    {
        Description = "Number of parallel checks.",
    };

    private static readonly Option<int?> s_retriesOption = new("--retries", "-r")
    {
        Description = "Retries after transient network errors.",
    };

    private static readonly Option<FileInfo> s_configOption = new("--config")
    {
        Description = "Additional JSON configuration (overrides appsettings.json).",
    };

    private static readonly Option<bool> s_verboseOption = new("--verbose", "-v")
    {
        Description = "Show banner, TLS details and debug logs.",
    };

    public static RootCommand Create()
    {
        s_configOption.AcceptExistingOnly();

        var root = new RootCommand("EmailPinger: checks whether mail servers are reachable (SMTP/IMAP/POP3).")
        {
            s_countryOption, s_mxOption, s_timeoutOption, s_parallelOption, s_retriesOption, s_configOption, s_verboseOption,
            AnalyzeCommand.Create(),
        };
        root.SetAction(RunAsync);
        return root;
    }

    private static async Task<int> RunAsync(ParseResult parse, CancellationToken cancellationToken)
    {
        IAnsiConsole console = AnsiConsole.Console;
        var countries = (parse.GetValue(s_countryOption) ?? [])
            .SelectMany(c => c.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(c => c.ToUpperInvariant())
            .Distinct()
            .ToArray();
        var verbose = parse.GetValue(s_verboseOption);

        using IHost host = BuildHost(parse, verbose);
        try
        {
            // Triggers ValidateOnStart, so an invalid configuration is reported immediately.
            await host.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OptionsValidationException ex)
        {
            console.MarkupLineInterpolated($"[red]Invalid configuration:[/]");
            foreach (var failure in ex.Failures)
            {
                console.MarkupLineInterpolated($"  [red]•[/] {failure}");
            }

            return ExitCodes.ConfigurationError;
        }

        try
        {
            IServiceProvider services = host.Services;
            PingerSettings settings = services.GetRequiredService<IOptions<PingerSettings>>().Value;
            IReadOnlyList<MailServerEndpoint> targets = await services.GetRequiredService<TargetSelector>()
                .SelectAsync(countries, parse.GetValue(s_mxOption), cancellationToken).ConfigureAwait(false);

            if (targets.Count == 0)
            {
                console.MarkupLine("[yellow]No servers match the selected filters.[/]");
                return ExitCodes.ConfigurationError;
            }

            ProbeRunner runner = services.GetRequiredService<ProbeRunner>();
            IReadOnlyList<ProbeResult> results = [];
            await console.Progress()
                .AutoClear(true)
                .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn(), new SpinnerColumn())
                .StartAsync(async ctx =>
                {
                    ProgressTask task = ctx.AddTask(string.Create(CultureInfo.CurrentCulture,
                        $"Checking {targets.Count} servers (timeout {settings.TimeoutSeconds:0.#} s)"), maxValue: targets.Count);
                    var progress = new Progress<ProbeResult>(_ => task.Increment(1));
                    results = await runner.RunAsync(targets, progress, cancellationToken).ConfigureAwait(false);
                }).ConfigureAwait(false);

            ConsoleReporter.Render(console, results, verbose);
            return results.All(r => r.IsReachable) ? ExitCodes.AllReachable : ExitCodes.SomeUnreachable;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            console.MarkupLine("[yellow]Cancelled.[/]");
            return ExitCodes.Cancelled;
        }
        finally
        {
            await host.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static IHost BuildHost(ParseResult parse, bool verbose)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
            DisableDefaults = false,
        });

        if (parse.GetValue(s_configOption) is { } configFile)
        {
            builder.Configuration.AddJsonFile(configFile.FullName, optional: false, reloadOnChange: false);
        }

        // Command-line values override the configuration (highest priority).
        var overrides = new Dictionary<string, string?>();
        AddOverride(overrides, nameof(PingerSettings.TimeoutSeconds), parse.GetValue(s_timeoutOption));
        AddOverride(overrides, nameof(PingerSettings.MaxParallelism), parse.GetValue(s_parallelOption));
        AddOverride(overrides, nameof(PingerSettings.Retries), parse.GetValue(s_retriesOption));
        builder.Configuration.AddInMemoryCollection(overrides);

        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Logging.SetMinimumLevel(verbose ? LogLevel.Debug : LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        // Startup errors (e.g. invalid configuration) are formatted and printed by this command.
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting", LogLevel.None);

        builder.Services.AddEmailPinger(builder.Configuration.GetSection(PingerSettings.SectionName));
        return builder.Build();
    }

    private static void AddOverride<T>(Dictionary<string, string?> overrides, string key, T? value)
        where T : struct, IFormattable
    {
        if (value is { } v)
        {
            overrides[$"{PingerSettings.SectionName}:{key}"] = v.ToString(null, CultureInfo.InvariantCulture);
        }
    }
}

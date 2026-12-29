# EmailPinger

Console tool for .NET 10 (LTS) and Visual Studio 2026 that checks whether mail servers are reachable.
By default it knows the core mail servers of large providers in **France** and **Russia**.
It works on its own. The library `EmailPinger.Core` can also be used by other programs, see [Use it as a library](#use-it-as-a-library).

## Quick start

Needs the .NET 10 SDK (10.0.100 or later). Run the commands in the folder with `EmailPinger.slnx`.

```bash
dotnet run --project EmailPinger.Cli                                                            # check all included servers
dotnet run --project EmailPinger.Cli -- analyze --host smtp.example.org --port 465 --tls Implicit   # examine one server
```

To use it on a computer without .NET, publish it once (`linux-x64` for Linux):

```bash
dotnet publish EmailPinger.Cli -c Release -r win-x64 --self-contained -o publish/win
```

> `EmailPinger` contacts every server in its list. Your network operator can see these connections. Limit them with `-c` or your own list where that matters. With `--mx`, connections to port 25 can look like spam to a provider.

## What is checked

For each server: DNS lookup → connection with MailKit (TLS / STARTTLS / plain text) →
greeting banner → clean `QUIT`/`LOGOUT`. It **does not log in** and **sends no mail**.
Certificates are validated strictly, so a TLS proxy or an invalid certificate is reported as `TlsFailed`.

With `--mx`, the MX records are also looked up by DNS and the incoming mail servers are checked on port 25.
Many internet providers block outgoing port 25. Timeouts there are often caused by your own connection.

## Packages (all open source, free, commercial use allowed)

| Purpose | Package | License |
|---|---|---|
| SMTP/IMAP/POP3, TLS, STARTTLS | MailKit | MIT |
| MX lookups | DnsClient | Apache-2.0 |
| Timeout and retry | Polly.Core | BSD-3-Clause |
| DI, configuration, logging, options validation | Microsoft.Extensions.* | MIT |
| Command line | System.CommandLine | MIT |
| Console output (tables, progress) | Spectre.Console | MIT |
| Tests | xunit.v3 | Apache-2.0 |
| Assertions | Shouldly | BSD-3-Clause |
| Mocks | NSubstitute | BSD-3-Clause |
| Code coverage | coverlet.MTP | MIT |

Build settings and package versions are in the four project files. If several projects use the same package, change its version in each of them.

## Structure

```
EmailPinger.slnx
├─ EmailPinger.Core              library
│  ├─ Configuration              settings and their validation
│  ├─ MxLookup                   MX lookup
│  ├─ Probing                    measuring one server (MailKit, SOCKS5)
│  └─ Analysis                   interpreting measurements (diagnosis, failure classes)
├─ EmailPinger.Cli               console app (Generic Host, System.CommandLine, Spectre.Console)
│  ├─ Commands                   default check and analyze
│  ├─ Reporting                  console output
│  └─ appsettings.json           server list and settings
├─ EmailPinger.Core.Tests        offline unit tests (local fake mail server, mocks)
└─ EmailPinger.IntegrationTests  real network tests, one test case per server
```

Practices used in the project: `TreatWarningsAsErrors`, .NET analyzers (`latest-recommended`),
generated options validator with `ValidateOnStart`, `LoggerMessage` logging, dependency injection
through interfaces, `CancellationToken` throughout.

## Included servers (`EmailPinger.Cli/appsettings.json`)

| Country | Provider | SMTP (465, TLS) | IMAP (993, TLS) | MX domain |
|---|---|---|---|---|
| FR | Orange | smtp.orange.fr | imap.orange.fr | orange.fr |
| FR | Free | smtp.free.fr | imap.free.fr | free.fr |
| FR | SFR | smtp.sfr.fr | imap.sfr.fr | sfr.fr |
| FR | La Poste | smtp.laposte.net | imap.laposte.net | laposte.net |
| FR | Bouygues (Bbox) | smtp.bbox.fr | imap.bbox.fr | bbox.fr |
| RU | Yandex | smtp.yandex.ru | imap.yandex.ru | yandex.ru |
| RU | Mail.ru | smtp.mail.ru | imap.mail.ru | mail.ru |
| RU | Rambler | smtp.rambler.ru | imap.rambler.ru | rambler.ru |

More servers can be added in `appsettings.json`, or in your own file for `--config` (`Protocol`: Smtp/Imap/Pop3, `Tls`: None/Implicit/StartTls).
Invalid entries (e.g. port 0 or a three-letter country code) are rejected at startup with a clear message.

```json
{
  "EmailPinger": {
    "Servers": [
      { "Country": "XX", "Provider": "My provider", "Host": "smtp.example.org", "Port": 465, "Protocol": "Smtp", "Tls": "Implicit" }
    ]
  }
}
```

Run it with `--config my.json -c XX`. The file is laid over the included list entry by entry: your first server replaces the first included one, and the rest of the included list stays. Therefore choose a country code that is not in the list and select it with `-c`.

## Visual Studio 2026

1. Open `EmailPinger.slnx` and choose `EmailPinger.Cli` as the startup project.
2. Pick a launch profile (`All servers`, `France`, `Russia incl. MX`) and press **F5**.
3. The **Test Explorer** lists the unit tests and the integration tests (`France_…` / `Russia_…`, one per server).

The tests run on the Microsoft Testing Platform (set in `global.json`), which Visual Studio 2026 supports directly.

## Command line

```bash
dotnet run --project EmailPinger.Cli                            # all servers
dotnet run --project EmailPinger.Cli -- -c FR -v                # France only, with banner and TLS details
dotnet run --project EmailPinger.Cli -- -c RU --mx              # Russia incl. MX on port 25
dotnet run --project EmailPinger.Cli -- -t 5 -r 2 -p 16         # timeout 5 s, 2 retries, 16 in parallel
dotnet run --project EmailPinger.Cli -- --config my.json        # additional configuration

dotnet test --project EmailPinger.Core.Tests                  # offline unit tests
dotnet test --project EmailPinger.Core.Tests -- --coverlet    # with code coverage
dotnet test --project EmailPinger.IntegrationTests            # real reachability
```

Exit codes: `0` all reachable, `1` at least one not reachable, `2` configuration error, `130` cancelled.

## Interpreting measurements (`analyze`)

`analyze` is a separate command for one mail endpoint and, optionally, a matching control endpoint. It checks without logging in and without sending a message. It reads no lab configuration, no logs and no active simulation rules. It takes several single samples without automatic retries; with pairs, the order alternates.

```powershell
# A comparison through another DNS resolver makes the result more meaningful.
dotnet run --project EmailPinger.Cli -- analyze --host smtp.example.org --port 465 --tls Implicit --control-dns 9.9.9.9:53

# The following examples use MailNetworkLab, a separate and optional program that simulates mail servers and faults.
# It runs with its portable default configuration.
dotnet run --project EmailPinger.Cli -- analyze --host 127.0.0.1 --port 25250 --control-port 25270 --samples 3 --timeout-ms 1000

# Same name through two explicit local resolvers; the system's DNS settings are not touched.
dotnet run --project EmailPinger.Cli -- analyze --host blocked.test --port 25250 --dns 127.0.0.1:25254 --control-port 25270 --control-dns 127.0.0.1:25274

# A test with implicit TLS; the PEM must have been exported by the current lab instance.
dotnet run --project EmailPinger.Cli -- analyze --host blocked.test --port 25251 --dns 127.0.0.1:25254 --control-port 25271 --control-dns 127.0.0.1:25274 --tls Implicit --pin <path to MailNetworkLab>/run/lab.pem
```

Without `--dns` the application uses the system resolver. With `--dns` it explicitly asks for IPv4 A records only. Without `--pin` the normal system certificate validation stays active; `--pin` is an explicit check for a known test certificate, including name and validity. A DNS comparison is only meaningful if you expect comparable answers for the same name. In the packet topology each side deliberately returns its own addresses for the control and the test path, so different addresses are not automatically an anomaly there.

`Total` (or `Total time`) measures from start to result, including DNS, connection attempts and, where applicable, retries and closing the connection. `TCP` is only the successful TCP connect of the last attempt. `Setup` contains TCP and the complete mail/TLS setup until the session has started. If that setup fails, `Setup` stays empty instead of comparing a partial value with a complete setup. DNS and each connection attempt have separate deadlines, so the total time can exceed a single deadline. A difference of a few milliseconds is not a reliable finding without repeated measurements. `analyze` only reports a conspicuous setup time with at least three successful samples per path, a median difference of at least 100 ms and a target median at least twice as high. This heuristic does not measure throughput.

The console summary orders plausible explanations by the strength of the observed signal and by repeatability, not by statistical probability. A timeout before TCP can fit, for example, a routing problem, an offline target or a silent packet filter. A timeout after a successful TCP connect looks different; a missing STARTTLS offer alone does not tell server configuration from stripping. If the control endpoint does not work reliably, the summary gives no reliable path-specific finding.

## Use it as a library

Clone this repository next to your project and reference the library:

```xml
<ProjectReference Include="..\EmailPinger\EmailPinger.Core\EmailPinger.Core.csproj" />
```

```csharp
using EmailPinger.Core.Analysis;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

var probe = new MailKitServerProbe(
    new MailKitClientFactory(),
    Options.Create(new PingerSettings { TimeoutSeconds = 5, Retries = 0 }),
    NullLogger<MailKitServerProbe>.Instance);

ProbeResult result = await probe.ProbeAsync(new MailServerEndpoint
{
    Country = "XX",
    Provider = "My provider",
    Host = "smtp.example.org",
    Port = 465,
    Protocol = MailProtocol.Smtp,
    Tls = TlsMode.Implicit,
});

Console.WriteLine($"{result.Status} in phase {result.Stage}, class {FailureClassification.Classify(result).ToOoni()}");
```

With dependency injection, `services.AddEmailPinger(configuration.GetSection("EmailPinger"))` registers everything, including the checked settings. The program EmergencyKit uses the library to rate Delta Chat's mail servers.

## Failure classes and SOCKS5

These parts of `EmailPinger.Core` are mainly meant for other programs.

`FailureClassification.Classify(result)` assigns a sample to the step at which it failed, using the classes of [OONI Web Connectivity](https://github.com/ooni/spec/blob/master/nettests/ts-017-web-connectivity.md): `Dns`, `TcpIp`, `Tls`, `MailProtocol` or `None`. `ToOoni()` returns OONI's names (`dns`, `tcp_ip`, `http-failure`, `false`); TLS and the mail protocol share one name there, because OONI reports TLS and application errors together as `http-failure`.

`FailureClassification.Compare(target, control)` compares samples of a target with samples of a control path [the way OONI reads them](https://ooni.org/support/interpreting-ooni-data/): if only the target fails, the most frequent failure class is a sign of blocking; if both fail, it is not a sign (server or path broken anyway); if the control is inconsistent or missing, the result stays open (`null`). A sign is not proof: an overloaded server can also fail only on the target path.

`MailKitServerProbe.ProbeViaSocks5Async(endpoint, proxy, ct)` checks the same sequence through a SOCKS5 proxy (RFC 1928, without authentication). The proxy resolves the name, so there is no DNS step, and a DNS error behind the proxy shows up as `TcpIp`. If the proxy answers with an error code, it is treated like the matching socket error (e.g. 5 → connection refused).

using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EmailPinger.IntegrationTests;

/// <summary>
/// Real network tests against the core mail servers from appsettings.json.
/// Each server shows up as its own test case in the test explorer.
/// Needs internet access, so it is a separate project and not part of CI.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MailServerReachabilityTests
{
    private static readonly PingerSettings s_settings = LoadSettings();

    public static TheoryData<string, string, string, int> France() => ForCountry("FR");

    public static TheoryData<string, string, string, int> Russia() => ForCountry("RU");

    [Theory]
    [MemberData(nameof(France))]
    public Task France_MailServer_IsReachable(string provider, string protocol, string host, int port) =>
        AssertReachableAsync(provider, protocol, host, port);

    [Theory]
    [MemberData(nameof(Russia))]
    public Task Russia_MailServer_IsReachable(string provider, string protocol, string host, int port) =>
        AssertReachableAsync(provider, protocol, host, port);

    private static async Task AssertReachableAsync(string provider, string protocol, string host, int port)
    {
        MailServerEndpoint server = s_settings.Servers.Single(s => s.Host == host && s.Port == port);
        var probe = new MailKitServerProbe(
            new MailKitClientFactory(),
            Options.Create(new PingerSettings { TimeoutSeconds = 10, Retries = 1 }),
            NullLogger<MailKitServerProbe>.Instance);

        ProbeResult result = await probe.ProbeAsync(server, TestContext.Current.CancellationToken);

        result.IsReachable.ShouldBeTrue($"{provider} {protocol} {host}:{port}: {result.Status} – {result.Error}");
    }

    private static TheoryData<string, string, string, int> ForCountry(string country)
    {
        var data = new TheoryData<string, string, string, int>();
        foreach (MailServerEndpoint s in s_settings.Servers.Where(s => s.Country == country))
        {
            data.Add(s.Provider, s.Protocol.ToString(), s.Host, s.Port);
        }

        return data;
    }

    private static PingerSettings LoadSettings() =>
        new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .Build()
            .GetSection(PingerSettings.SectionName)
            .Get<PingerSettings>()
        ?? throw new InvalidOperationException("Section EmailPinger is missing.");
}

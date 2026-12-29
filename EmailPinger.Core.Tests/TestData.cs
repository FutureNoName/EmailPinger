using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EmailPinger.Core.Tests;

internal static class TestData
{
    public static MailServerEndpoint Endpoint(
        string host = "127.0.0.1",
        int port = 25,
        MailProtocol protocol = MailProtocol.Smtp,
        TlsMode tls = TlsMode.None,
        string country = "XX") => new()
        {
            Country = country,
            Provider = "Fake",
            Host = host,
            Port = port,
            Protocol = protocol,
            Tls = tls,
        };

    public static MailKitServerProbe Probe(double timeoutSeconds = 3, int retries = 0) =>
        new(new MailKitClientFactory(),
            Options.Create(new PingerSettings { TimeoutSeconds = timeoutSeconds, Retries = retries }),
            NullLogger<MailKitServerProbe>.Instance);

    public static PingerSettings BundledSettings()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))
            .Build();
        return configuration.GetSection(PingerSettings.SectionName).Get<PingerSettings>()
               ?? throw new InvalidOperationException("Section EmailPinger is missing.");
    }
}

using DnsClient;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.MxLookup;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EmailPinger.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers all EmailPinger services, including the validated configuration.</summary>
    public static IServiceCollection AddEmailPinger(this IServiceCollection services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(section);

        services.AddOptions<PingerSettings>()
            .Bind(section)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PingerSettings>, PingerSettingsValidator>();

        services.AddSingleton<ILookupClient>(_ => new LookupClient(new LookupClientOptions
        {
            Timeout = TimeSpan.FromSeconds(5),
            Retries = 1,
            UseCache = true,
        }));
        services.AddSingleton<IMxResolver, DnsClientMxResolver>();
        services.AddSingleton<IMailClientFactory, MailKitClientFactory>();
        services.AddSingleton<IMailServerProbe, MailKitServerProbe>();
        services.AddSingleton<ProbeRunner>();
        services.AddSingleton<TargetSelector>();
        return services;
    }
}

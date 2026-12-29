using EmailPinger.Core.Configuration;
using Microsoft.Extensions.Options;

namespace EmailPinger.Core.Tests.Configuration;

public sealed class ConfigurationTests
{
    private readonly PingerSettingsValidator _validator = new();

    [Fact]
    public void BundledAppSettings_AreValid()
    {
        ValidateOptionsResult result = _validator.Validate(null, TestData.BundledSettings());

        result.Succeeded.ShouldBeTrue(result.FailureMessage);
    }

    [Theory]
    [InlineData("FR")]
    [InlineData("RU")]
    public void BundledAppSettings_CoverCountry(string country)
    {
        PingerSettings settings = TestData.BundledSettings();

        settings.Servers.ShouldContain(s => s.Country == country && s.Protocol == MailProtocol.Smtp);
        settings.Servers.ShouldContain(s => s.Country == country && s.Protocol == MailProtocol.Imap);
        settings.MxDomains.ShouldContain(d => d.Country == country);
    }

    [Fact]
    public void BundledAppSettings_HaveNoDuplicateEndpoints()
    {
        var endpoints = TestData.BundledSettings().Servers
            .Select(s => $"{s.Host}:{s.Port}".ToUpperInvariant())
            .ToList();

        endpoints.Distinct().Count().ShouldBe(endpoints.Count);
    }

    [Fact]
    public void Validator_RejectsInvalidEndpoint()
    {
        var settings = new PingerSettings
        {
            Servers = [TestData.Endpoint(port: 0, country: "FRA")],
        };

        ValidateOptionsResult result = _validator.Validate(null, settings);

        result.Failed.ShouldBeTrue();
        result.FailureMessage.ShouldContain("Port");
        result.FailureMessage.ShouldContain("Country");
    }

    [Fact]
    public void Validator_RejectsOutOfRangeSettings()
    {
        ValidateOptionsResult result = _validator.Validate(null, new PingerSettings { TimeoutSeconds = 0, MaxParallelism = 0 });

        result.Failed.ShouldBeTrue();
    }
}

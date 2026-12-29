using DnsClient;
using EmailPinger.Core.Configuration;
using EmailPinger.Core.MxLookup;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace EmailPinger.Core.Tests;

public sealed class TargetSelectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly PingerSettings s_settings = new()
    {
        Servers =
        [
            TestData.Endpoint(host: "smtp.example.fr", port: 465, country: "FR"),
            TestData.Endpoint(host: "smtp.example.ru", port: 465, country: "RU"),
        ],
        MxDomains =
        [
            new MxDomain { Country = "FR", Provider = "Example", Domain = "example.fr" },
            new MxDomain { Country = "RU", Provider = "Broken", Domain = "broken.ru" },
        ],
    };

    private readonly IMxResolver _mx = Substitute.For<IMxResolver>();

    private TargetSelector Create() => new(Options.Create(s_settings), _mx, NullLogger<TargetSelector>.Instance);

    [Fact]
    public async Task FiltersByCountry_CaseInsensitive()
    {
        IReadOnlyList<MailServerEndpoint> targets = await Create().SelectAsync(["fr"], includeMx: false, Ct);

        targets.ShouldHaveSingleItem().Host.ShouldBe("smtp.example.fr");
        await _mx.DidNotReceive().ResolveAsync(Arg.Any<MxDomain>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EmptyFilter_ReturnsAllCountries()
    {
        IReadOnlyList<MailServerEndpoint> targets = await Create().SelectAsync([], includeMx: false, Ct);

        targets.Count.ShouldBe(2);
    }

    [Fact]
    public async Task IncludeMx_AddsResolvedServers_AndSkipsFailedLookups()
    {
        _mx.ResolveAsync(Arg.Is<MxDomain>(d => d.Domain == "example.fr"), Arg.Any<CancellationToken>())
            .Returns([TestData.Endpoint(host: "mx.example.fr", country: "FR")]);
        _mx.ResolveAsync(Arg.Is<MxDomain>(d => d.Domain == "broken.ru"), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DnsResponseException("SERVFAIL"));

        IReadOnlyList<MailServerEndpoint> targets = await Create().SelectAsync([], includeMx: true, Ct);

        targets.Select(t => t.Host).ShouldBe(["smtp.example.fr", "smtp.example.ru", "mx.example.fr"]);
    }
}

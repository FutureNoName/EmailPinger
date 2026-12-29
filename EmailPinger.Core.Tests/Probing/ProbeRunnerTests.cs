using EmailPinger.Core.Configuration;
using EmailPinger.Core.Probing;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace EmailPinger.Core.Tests.Probing;

public sealed class ProbeRunnerTests
{
    [Fact]
    public async Task Run_ProbesAllServers_AndPreservesOrder()
    {
        var servers = Enumerable.Range(1, 20).Select(i => TestData.Endpoint(host: $"h{i}.test")).ToList();
        IMailServerProbe probe = Substitute.For<IMailServerProbe>();
        probe.ProbeAsync(Arg.Any<MailServerEndpoint>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                await Task.Delay(Random.Shared.Next(1, 20));
                return new ProbeResult(call.Arg<MailServerEndpoint>(), ProbeStatus.Ok);
            });
        var reported = 0;
        var progress = new SynchronousProgress<ProbeResult>(_ => Interlocked.Increment(ref reported));

        var runner = new ProbeRunner(probe, Options.Create(new PingerSettings { MaxParallelism = 4 }));
        IReadOnlyList<ProbeResult> results = await runner.RunAsync(servers, progress, TestContext.Current.CancellationToken);

        results.Select(r => r.Server.Host).ShouldBe(servers.Select(s => s.Host));
        reported.ShouldBe(servers.Count);
        await probe.Received(servers.Count).ProbeAsync(Arg.Any<MailServerEndpoint>(), Arg.Any<CancellationToken>());
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}

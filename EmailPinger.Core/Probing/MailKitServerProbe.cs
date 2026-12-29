using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using DnsClient;
using EmailPinger.Core.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;
using Polly.Timeout;

namespace EmailPinger.Core.Probing;

/// <summary>
/// Checks a mail server with MailKit: DNS → connection (+TLS/STARTTLS) → greeting → QUIT/LOGOUT.
/// It neither authenticates nor sends a message.
/// A Polly resilience pipeline handles timeouts and retries.
/// </summary>
public sealed partial class MailKitServerProbe : IMailServerProbe
{
    private readonly IMailClientFactory _clientFactory;
    private readonly PingerSettings _settings;
    private readonly ILogger<MailKitServerProbe> _logger;
    private readonly ResiliencePipeline _pipeline;

    public MailKitServerProbe(
        IMailClientFactory clientFactory,
        IOptions<PingerSettings> settings,
        ILogger<MailKitServerProbe> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _clientFactory = clientFactory;
        _settings = settings.Value;
        _logger = logger;
        _pipeline = BuildPipeline(_settings);
    }

    public async Task<ProbeResult> ProbeAsync(MailServerEndpoint server, CancellationToken cancellationToken = default)
        => await ProbeAsync(server, static (host, ct) => Dns.GetHostAddressesAsync(host, ct), null, cancellationToken)
            .ConfigureAwait(false);

    /// <summary>A caller can select an explicit DNS observer without changing the machine's resolver.</summary>
    public async Task<ProbeResult> ProbeAsync(MailServerEndpoint server,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve, X509Certificate2? certificatePin,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(resolve);

        var clock = Stopwatch.StartNew();
        using var dnsDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        dnsDeadline.CancelAfter(_settings.Timeout);
        IPAddress[] addresses;
        try
        {
            addresses = IPAddress.TryParse(server.Host, out IPAddress? literal) ? [literal]
                : await resolve(server.Host, dnsDeadline.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is SocketException or DnsResponseException or OperationCanceledException or TimeoutException)
        {
            DnsResponseCode? response = (ex as DnsResponseException)?.Code;
            ProbeStatus status = dnsDeadline.IsCancellationRequested || ex is TimeoutException or OperationCanceledException
                || response == DnsResponseCode.ConnectionTimeout || ex.GetBaseException() is TimeoutException or SocketException { SocketErrorCode: SocketError.TimedOut }
                ? ProbeStatus.Timeout : ProbeStatus.DnsFailed;
            LogProbeFailed(server, status, ex.Message);
            return new ProbeResult(server, status, DnsTime: clock.Elapsed, Error: FirstLine(ex.Message), Attempts: 0)
            {
                Stage = ProbeStage.Dns,
                Elapsed = clock.Elapsed,
                DnsResponse = response,
            };
        }

        TimeSpan dnsTime = clock.Elapsed;
        if (addresses.Length == 0)
        {
            return new ProbeResult(server, ProbeStatus.DnsFailed, DnsTime: dnsTime, Error: "No IP address found.", Attempts: 0)
            {
                Stage = ProbeStage.Dns,
                Elapsed = clock.Elapsed,
            };
        }

        // Use the same DNS answers for the socket and the report; keep the original name for TLS.
        return await ConnectAsync(server, (socket, ct) => socket.ConnectAsync(addresses, server.Port, ct).AsTask(),
            addresses, dnsTime, certificatePin, clock, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Probes through a SOCKS5 proxy (RFC 1928, CONNECT without authentication), the way a client with a proxy
    /// would connect. The proxy resolves the name, so there is no DNS stage: a name the proxy cannot resolve shows
    /// as a failed TCP stage (SOCKS5 has no separate reply code for it).
    /// </summary>
    public async Task<ProbeResult> ProbeViaSocks5Async(MailServerEndpoint server, DnsEndPoint proxy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(proxy);
        return await ConnectAsync(server, async (socket, ct) =>
            {
                await socket.ConnectAsync(proxy.Host, proxy.Port, ct).ConfigureAwait(false);
                await Socks5.ConnectAsync(socket, server.Host, server.Port, ct).ConfigureAwait(false);
            },
            [], null, null, Stopwatch.StartNew(), cancellationToken).ConfigureAwait(false);
    }

    private async Task<ProbeResult> ConnectAsync(MailServerEndpoint server, Func<Socket, CancellationToken, Task> connect,
        IPAddress[] addresses, TimeSpan? dnsTime, X509Certificate2? certificatePin, Stopwatch clock, CancellationToken cancellationToken)
    {
        using var greeting = new GreetingCaptureLogger();
        var attempts = 0;
        ProbeStage stage = ProbeStage.Tcp;
        string? endpointAddress = null;
        string? tlsInfo = null;
        string? certificateProblem = null;
        string? negotiatedTls = null;
        TimeSpan? connectTime = null;
        TimeSpan? tcpTime = null;

        try
        {
            await _pipeline.ExecuteAsync(async ct =>
            {
                attempts++;
                stage = ProbeStage.Tcp;
                greeting.Reset();
                endpointAddress = tlsInfo = certificateProblem = negotiatedTls = null;
                tcpTime = connectTime = null;
                var start = Stopwatch.GetTimestamp();
                using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                await connect(socket, ct).ConfigureAwait(false);
                tcpTime = Stopwatch.GetElapsedTime(start);
                // Through a proxy the socket peer is the proxy, not the server.
                if (addresses.Length > 0 && socket.RemoteEndPoint is IPEndPoint remote)
                {
                    endpointAddress = (remote.Address.IsIPv4MappedToIPv6 ? remote.Address.MapToIPv4() : remote.Address).ToString();
                }

                stage = server.Tls switch
                {
                    TlsMode.Implicit => ProbeStage.TlsOrGreeting,
                    TlsMode.StartTls => ProbeStage.StartTlsOrMailProtocol,
                    _ => ProbeStage.MailProtocol,
                };
                using IMailService client = _clientFactory.Create(server.Protocol, greeting);
                // One per-attempt timer (Polly), not competing socket and pipeline timers.
                client.Timeout = Timeout.Infinite;
                client.ServerCertificateValidationCallback = (_, certificate, _, errors) =>
                {
                    certificateProblem = errors == SslPolicyErrors.None || !_settings.ValidateCertificates ? null : errors.ToString();
                    tlsInfo = certificate?.Subject;
                    if (certificatePin is not null)
                    {
                        DateTime now = DateTime.UtcNow;
                        var valid = certificate is X509Certificate2 presented
                            && presented.RawDataMemory.Span.SequenceEqual(certificatePin.RawDataMemory.Span)
                            && presented.NotBefore.ToUniversalTime() <= now && now <= presented.NotAfter.ToUniversalTime()
                            && (errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) == 0;
                        certificateProblem = valid ? null : "Pin, certificate name or validity period does not match.";
                        return valid;
                    }

                    return !_settings.ValidateCertificates || errors == SslPolicyErrors.None;
                };

                await client.ConnectAsync(socket, server.Host, server.Port, ToSocketOptions(server.Tls), ct).ConfigureAwait(false);
                connectTime = Stopwatch.GetElapsedTime(start);

                if (client.IsSecure)
                {
                    negotiatedTls = client.SslProtocol.ToString();
                    tlsInfo = $"{client.SslProtocol}, {client.SslCipherSuite}, certificate: {tlsInfo ?? "?"}";
                }

                stage = ProbeStage.Close;
                await client.DisconnectAsync(quit: true, ct).ConfigureAwait(false);
                stage = ProbeStage.Complete;
            }, cancellationToken).ConfigureAwait(false);

            LogProbeSucceeded(server, connectTime?.TotalMilliseconds ?? 0);
            return Result(ProbeStatus.Ok, null, null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var (status, message) = Classify(ex, certificateProblem);
            if (stage is ProbeStage.TlsOrGreeting or ProbeStage.StartTlsOrMailProtocol)
            {
                if (status == ProbeStatus.TlsFailed)
                {
                    stage = ProbeStage.Tls;
                }
                else if (stage == ProbeStage.TlsOrGreeting && greeting.Greeting is not null)
                {
                    stage = ProbeStage.MailProtocol;
                }
            }

            LogProbeFailed(server, status, message);
            return Result(status, message, ex);
        }

        ProbeResult Result(ProbeStatus status, string? message, Exception? ex) =>
            new(server, status, endpointAddress, dnsTime, connectTime, greeting.Greeting, tlsInfo, message, attempts)
            {
                Stage = stage,
                Elapsed = clock.Elapsed,
                TcpTime = tcpTime,
                CertificateProblem = certificateProblem,
                NegotiatedTls = negotiatedTls,
                SocketError = (ex?.GetBaseException() as SocketException)?.SocketErrorCode,
                SmtpStatusCode = ex is SmtpCommandException smtp ? (int)smtp.StatusCode : null,
                StartTlsUnavailable = server.Tls == TlsMode.StartTls && ex is NotSupportedException,
                ResolvedAddresses = [.. addresses.Select(ip => ip.ToString())],
            };
    }

    internal static SecureSocketOptions ToSocketOptions(TlsMode tls) => tls switch
    {
        TlsMode.None => SecureSocketOptions.None,
        TlsMode.Implicit => SecureSocketOptions.SslOnConnect,
        TlsMode.StartTls => SecureSocketOptions.StartTls,
        _ => throw new ArgumentOutOfRangeException(nameof(tls), tls, "Unknown TLS mode."),
    };

    internal static (ProbeStatus Status, string Message) Classify(Exception ex, string? certificateProblem = null) => ex switch
    {
        TimeoutRejectedException => (ProbeStatus.Timeout, "Timed out."),
        TimeoutException => (ProbeStatus.Timeout, "Timed out."),
        OperationCanceledException => (ProbeStatus.Timeout, "Timed out."),
        SocketException { SocketErrorCode: SocketError.ConnectionRefused } => (ProbeStatus.ConnectionRefused, ex.Message),
        SocketException { SocketErrorCode: SocketError.TimedOut } => (ProbeStatus.Timeout, ex.Message),
        SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData } => (ProbeStatus.DnsFailed, ex.Message),
        SocketException => (ProbeStatus.NetworkError, ex.Message),
        SslHandshakeException or System.Security.Authentication.AuthenticationException =>
            (ProbeStatus.TlsFailed, certificateProblem is null ? FirstLine(ex.Message) : $"Invalid certificate: {certificateProblem}"),
        ProtocolException or CommandException or NotSupportedException => (ProbeStatus.ProtocolError, FirstLine(ex.Message)),
        IOException => (ProbeStatus.NetworkError, FirstLine(ex.Message)),
        _ => (ProbeStatus.Error, FirstLine(ex.GetBaseException().Message)),
    };

    private static string FirstLine(string text)
    {
        var index = text.IndexOfAny(['\r', '\n']);
        return index < 0 ? text : text[..index];
    }

    private static ResiliencePipeline BuildPipeline(PingerSettings settings)
    {
        var builder = new ResiliencePipelineBuilder();

        if (settings.Retries > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = settings.Retries,
                Delay = TimeSpan.FromMilliseconds(500),
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                // Only retry transient network errors, not TLS or protocol errors.
                ShouldHandle = new PredicateBuilder()
                    .Handle<TimeoutRejectedException>()
                    .Handle<TimeoutException>()
                    .Handle<SocketException>(e => e.SocketErrorCode is SocketError.TimedOut or SocketError.ConnectionReset
                        or SocketError.NetworkUnreachable or SocketError.HostUnreachable)
                    .Handle<IOException>(),
            });
        }

        // Timeout per attempt (inside the retry).
        builder.AddTimeout(settings.Timeout);
        return builder.Build();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Server} reachable ({ConnectMs:0} ms)")]
    private partial void LogProbeSucceeded(MailServerEndpoint server, double connectMs);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Server} not reachable: {Status} – {Reason}")]
    private partial void LogProbeFailed(MailServerEndpoint server, ProbeStatus status, string reason);
}

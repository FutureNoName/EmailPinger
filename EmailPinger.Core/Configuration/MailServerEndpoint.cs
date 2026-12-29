using System.ComponentModel.DataAnnotations;

namespace EmailPinger.Core.Configuration;

/// <summary>A mail server to check.</summary>
public sealed record MailServerEndpoint
{
    /// <summary>ISO 3166 alpha-2 country code, e.g. "FR" or "RU".</summary>
    [Required]
    [RegularExpression("^[A-Za-z]{2}$", ErrorMessage = "Country must be a two-letter country code.")]
    public required string Country { get; init; }

    [Required]
    public required string Provider { get; init; }

    [Required]
    public required string Host { get; init; }

    [Range(1, 65535)]
    public required int Port { get; init; }

    public required MailProtocol Protocol { get; init; }

    public required TlsMode Tls { get; init; }

    public override string ToString() => $"{Country} {Provider} {Protocol} {Host}:{Port} ({Tls})";
}

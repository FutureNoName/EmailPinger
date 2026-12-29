using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace EmailPinger.Core.Configuration;

/// <summary>Configuration from the section <see cref="SectionName"/> (appsettings.json).</summary>
public sealed class PingerSettings
{
    public const string SectionName = "EmailPinger";

    /// <summary>Timeout per connection attempt in seconds.</summary>
    [Range(0.1, 300)]
    public double TimeoutSeconds { get; set; } = 8;

    /// <summary>Retries after transient network errors (0 = none).</summary>
    [Range(0, 5)]
    public int Retries { get; set; } = 1;

    /// <summary>Maximum number of parallel checks.</summary>
    [Range(1, 64)]
    public int MaxParallelism { get; set; } = 8;

    /// <summary>Validate the server certificate strictly (recommended).</summary>
    public bool ValidateCertificates { get; set; } = true;

    [ValidateEnumeratedItems]
    public IList<MailServerEndpoint> Servers { get; init; } = [];

    [ValidateEnumeratedItems]
    public IList<MxDomain> MxDomains { get; init; } = [];

    public TimeSpan Timeout => TimeSpan.FromSeconds(TimeoutSeconds);
}

/// <summary>Validator generated at compile time (no reflection, AOT-compatible).</summary>
[OptionsValidator]
public sealed partial class PingerSettingsValidator : IValidateOptions<PingerSettings>;

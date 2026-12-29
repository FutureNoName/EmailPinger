using System.ComponentModel.DataAnnotations;

namespace EmailPinger.Core.Configuration;

/// <summary>Mail domain whose MX records are looked up by DNS at run time.</summary>
public sealed record MxDomain
{
    [Required]
    [RegularExpression("^[A-Za-z]{2}$", ErrorMessage = "Country must be a two-letter country code.")]
    public required string Country { get; init; }

    [Required]
    public required string Provider { get; init; }

    [Required]
    public required string Domain { get; init; }
}

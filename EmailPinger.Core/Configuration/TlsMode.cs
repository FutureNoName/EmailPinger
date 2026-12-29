namespace EmailPinger.Core.Configuration;

/// <summary>Kind of transport encryption.</summary>
public enum TlsMode
{
    /// <summary>Unencrypted (e.g. MX on port 25, banner only).</summary>
    None,

    /// <summary>TLS from the first byte (465, 993, 995).</summary>
    Implicit,

    /// <summary>Starts in plain text, then upgrades with STARTTLS (25, 587, 143, 110).</summary>
    StartTls,
}

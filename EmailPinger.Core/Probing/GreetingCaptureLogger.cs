using System.Text;
using MailKit;

namespace EmailPinger.Core.Probing;

/// <summary>
/// MailKit protocol logger that only keeps the first server line (greeting banner).
/// No client data is stored.
/// </summary>
internal sealed class GreetingCaptureLogger : IProtocolLogger
{
    private const int MaxLength = 512;
    private readonly StringBuilder _buffer = new();
    private bool _complete;

    public IAuthenticationSecretDetector? AuthenticationSecretDetector { get; set; }

    /// <summary>First line received from the server, or null.</summary>
    public string? Greeting => _buffer.Length == 0 ? null : _buffer.ToString();

    public void LogConnect(Uri uri) => Reset();

    internal void Reset()
    {
        // New connection attempt (e.g. a retry): discard the previous banner.
        _buffer.Clear();
        _complete = false;
    }

    public void LogClient(byte[] buffer, int offset, int count)
    {
        // Client data is ignored on purpose.
    }

    public void LogServer(byte[] buffer, int offset, int count)
    {
        if (_complete)
        {
            return;
        }

        var text = Encoding.ASCII.GetString(buffer, offset, count);
        var newline = text.IndexOf('\n', StringComparison.Ordinal);
        _buffer.Append(newline >= 0 ? text[..newline] : text);
        if (newline >= 0 || _buffer.Length >= MaxLength)
        {
            _complete = true;
            var trimmed = _buffer.ToString().TrimEnd('\r');
            _buffer.Clear().Append(trimmed.Length > MaxLength ? trimmed[..MaxLength] : trimmed);
        }
    }

    public void Dispose()
    {
        // No resources to release.
    }
}

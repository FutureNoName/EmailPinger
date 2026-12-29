using System.Net;
using System.Net.Sockets;
using System.Text;

namespace EmailPinger.Core.Tests.Fakes;

/// <summary>
/// Local TCP server that sends a greeting banner and answers every client line
/// with a reply chosen by a function. Enough for plain-text MailKit handshakes.
/// </summary>
internal sealed class ScriptedMailServer : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;

    public ScriptedMailServer(string? greeting, Func<string, string?>? respond = null)
    {
        _listener.Start();
        _acceptLoop = AcceptLoopAsync(greeting, respond ?? (_ => null));
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public int ConnectionCount { get; private set; }

    public static ScriptedMailServer Smtp(string greeting = "220 fake.local ESMTP ready") =>
        new(greeting, line => line.ToUpperInvariant() switch
        {
            var l when l.StartsWith("EHLO", StringComparison.Ordinal) => "250-fake.local\r\n250 HELP",
            var l when l.StartsWith("QUIT", StringComparison.Ordinal) => "221 bye",
            _ => "502 not implemented",
        });

    public static ScriptedMailServer Imap() =>
        new("* OK fake IMAP ready", line =>
        {
            var parts = line.Split(' ', 2);
            var (tag, command) = (parts[0], parts.Length > 1 ? parts[1].ToUpperInvariant() : string.Empty);
            return command switch
            {
                "CAPABILITY" => $"* CAPABILITY IMAP4rev1\r\n{tag} OK done",
                "LOGOUT" => $"* BYE\r\n{tag} OK done",
                _ => $"{tag} BAD unknown",
            };
        });

    public static ScriptedMailServer Pop3() =>
        new("+OK fake POP3 ready", line => line.ToUpperInvariant() switch
        {
            "CAPA" => "+OK\r\nUSER\r\n.",
            "QUIT" => "+OK bye",
            _ => "-ERR unknown",
        });

    private async Task AcceptLoopAsync(string? greeting, Func<string, string?> respond)
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_cts.Token);
                ConnectionCount++;
                _ = HandleAsync(client, greeting, respond);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException) when (_cts.IsCancellationRequested)
        {
            // Stop() raced with a pending accept.
        }
    }

    private async Task HandleAsync(TcpClient client, string? greeting, Func<string, string?> respond)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

                if (greeting is null)
                {
                    // The server stays silent, so the client runs into the timeout.
                    await Task.Delay(Timeout.Infinite, _cts.Token);
                    return;
                }

                await writer.WriteLineAsync(greeting.AsMemory(), _cts.Token);
                while (await reader.ReadLineAsync(_cts.Token) is { } line)
                {
                    if (respond(line) is { } answer)
                    {
                        await writer.WriteLineAsync(answer.AsMemory(), _cts.Token);
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException)
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _listener.Stop();
        await _acceptLoop;
        _cts.Dispose();
    }
}

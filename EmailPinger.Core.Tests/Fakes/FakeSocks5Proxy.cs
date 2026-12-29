using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace EmailPinger.Core.Tests.Fakes;

/// <summary>SOCKS5 server for tests: answers with a fixed reply code; on success (0) it forwards to the requested target.</summary>
internal sealed class FakeSocks5Proxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;

    public FakeSocks5Proxy(byte reply = 0)
    {
        _listener.Start();
        _loop = Task.Run(() => RunAsync(reply));
    }

    public DnsEndPoint EndPoint => new("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port);

    /// <summary>Host names the clients asked for, in order.</summary>
    public List<string> Requests { get; } = [];

    private async Task RunAsync(byte reply)
    {
        try
        {
            while (true)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = Task.Run(() => HandleAsync(client, reply));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException
            || (ex is InvalidOperationException && _stop.IsCancellationRequested))
        {
            // Stopped; Stop() may race with a pending accept.
        }
    }

    private async Task HandleAsync(TcpClient client, byte reply)
    {
        using (client)
        {
            try
            {
                NetworkStream stream = client.GetStream();
                var greeting = new byte[3];
                await stream.ReadExactlyAsync(greeting, _stop.Token);
                await stream.WriteAsync(new byte[] { 5, 0 }, _stop.Token);
                var head = new byte[5];
                await stream.ReadExactlyAsync(head, _stop.Token);
                // Type 3: head[4] is the name length; type 1: head[4] is the first of four address bytes.
                var name = new byte[head[3] == 3 ? head[4] : 3];
                await stream.ReadExactlyAsync(name, _stop.Token);
                var portBytes = new byte[2];
                await stream.ReadExactlyAsync(portBytes, _stop.Token);
                var host = head[3] == 3 ? Encoding.ASCII.GetString(name) : new IPAddress([head[4], .. name]).ToString();
                lock (Requests)
                {
                    Requests.Add(host);
                }

                await stream.WriteAsync(new byte[] { 5, reply, 0, 1, 0, 0, 0, 0, 0, 0 }, _stop.Token);
                if (reply != 0)
                {
                    return;
                }

                using var upstream = new TcpClient();
                await upstream.ConnectAsync(host, BinaryPrimitives.ReadUInt16BigEndian(portBytes), _stop.Token);
                NetworkStream server = upstream.GetStream();
                await Task.WhenAny(stream.CopyToAsync(server, _stop.Token), server.CopyToAsync(stream, _stop.Token));
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or EndOfStreamException)
            {
                // Client went away.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _loop;
        _stop.Dispose();
    }
}

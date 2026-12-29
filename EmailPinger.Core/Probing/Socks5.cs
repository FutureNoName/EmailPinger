using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace EmailPinger.Core.Probing;

/// <summary>
/// Minimal SOCKS5 client (RFC 1928): no authentication, CONNECT only. Reply codes become <see cref="SocketException"/>s,
/// so the probe classifies them like direct connection errors.
/// </summary>
internal static class Socks5
{
    public static async Task ConnectAsync(Socket socket, string host, int port, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Encoding.ASCII.GetByteCount(host), 255, nameof(host));
        using var stream = new NetworkStream(socket, ownsSocket: false);
        await stream.WriteAsync(new byte[] { 5, 1, 0 }, cancellationToken).ConfigureAwait(false);
        var choice = new byte[2];
        await stream.ReadExactlyAsync(choice, cancellationToken).ConfigureAwait(false);
        if (choice[0] != 5 || choice[1] != 0)
        {
            throw new SocketException((int)SocketError.ProtocolNotSupported);
        }

        await stream.WriteAsync(Request(host, port), cancellationToken).ConfigureAwait(false);
        var head = new byte[4];
        await stream.ReadExactlyAsync(head, cancellationToken).ConfigureAwait(false);
        if (head[0] != 5)
        {
            throw new SocketException((int)SocketError.ProtocolNotSupported);
        }

        if (head[1] != 0)
        {
            throw new SocketException((int)ToSocketError(head[1]));
        }

        var rest = head[3] switch
        {
            1 => 4 + 2,
            4 => 16 + 2,
            3 => await ReadLengthAsync(stream, cancellationToken).ConfigureAwait(false) + 2,
            _ => throw new SocketException((int)SocketError.ProtocolNotSupported),
        };
        await stream.ReadExactlyAsync(new byte[rest], cancellationToken).ConfigureAwait(false);
    }

    internal static byte[] Request(string host, int port)
    {
        byte[] address;
        byte type;
        if (IPAddress.TryParse(host, out IPAddress? ip))
        {
            address = ip.GetAddressBytes();
            type = ip.AddressFamily == AddressFamily.InterNetwork ? (byte)1 : (byte)4;
        }
        else
        {
            var name = Encoding.ASCII.GetBytes(host);
            address = [(byte)name.Length, .. name];
            type = 3;
        }

        var request = new byte[4 + address.Length + 2];
        request[0] = 5;
        request[1] = 1;
        request[3] = type;
        address.CopyTo(request, 4);
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(4 + address.Length), checked((ushort)port));
        return request;
    }

    /// <summary>RFC 1928 section 6.</summary>
    internal static SocketError ToSocketError(byte reply) => reply switch
    {
        2 => SocketError.AccessDenied,
        3 => SocketError.NetworkUnreachable,
        4 => SocketError.HostUnreachable,
        5 => SocketError.ConnectionRefused,
        6 => SocketError.TimedOut,
        7 or 8 => SocketError.OperationNotSupported,
        _ => SocketError.SocketError,
    };

    private static async Task<int> ReadLengthAsync(Stream stream, CancellationToken cancellationToken)
    {
        var length = new byte[1];
        await stream.ReadExactlyAsync(length, cancellationToken).ConfigureAwait(false);
        return length[0];
    }
}

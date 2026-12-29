using EmailPinger.Core.Configuration;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Net.Smtp;

namespace EmailPinger.Core.Probing;

/// <inheritdoc />
public sealed class MailKitClientFactory : IMailClientFactory
{
    public IMailService Create(MailProtocol protocol, IProtocolLogger protocolLogger) => protocol switch
    {
        MailProtocol.Smtp => new SmtpClient(protocolLogger),
        MailProtocol.Imap => new ImapClient(protocolLogger),
        MailProtocol.Pop3 => new Pop3Client(protocolLogger),
        _ => throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Unknown protocol."),
    };
}

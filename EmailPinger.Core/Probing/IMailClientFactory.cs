using EmailPinger.Core.Configuration;
using MailKit;

namespace EmailPinger.Core.Probing;

/// <summary>Creates MailKit clients; replaceable in tests.</summary>
public interface IMailClientFactory
{
    IMailService Create(MailProtocol protocol, IProtocolLogger protocolLogger);
}

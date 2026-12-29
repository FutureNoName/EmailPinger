using System.Text;
using EmailPinger.Core.Probing;

namespace EmailPinger.Core.Tests.Probing;

public sealed class GreetingCaptureLoggerTests
{
    [Fact]
    public void CapturesOnlyFirstLine_AcrossChunks()
    {
        var logger = new GreetingCaptureLogger();
        Write(logger, "220 mail.exa");
        Write(logger, "mple.fr ESMTP\r\n250 more");
        Write(logger, "ignored\r\n");

        logger.Greeting.ShouldBe("220 mail.example.fr ESMTP");
    }

    [Fact]
    public void NewConnection_ResetsGreeting()
    {
        var logger = new GreetingCaptureLogger();
        Write(logger, "220 first\r\n");
        logger.LogConnect(new Uri("smtp://example.fr"));
        Write(logger, "220 second\r\n");

        logger.Greeting.ShouldBe("220 second");
    }

    [Fact]
    public void ClientData_IsIgnored()
    {
        var logger = new GreetingCaptureLogger();
        var data = Encoding.ASCII.GetBytes("EHLO secret\r\n");
        logger.LogClient(data, 0, data.Length);

        logger.Greeting.ShouldBeNull();
    }

    private static void Write(GreetingCaptureLogger logger, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        logger.LogServer(bytes, 0, bytes.Length);
    }
}

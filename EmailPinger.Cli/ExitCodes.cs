namespace EmailPinger.Cli;

internal static class ExitCodes
{
    public const int AllReachable = 0;
    public const int SomeUnreachable = 1;
    public const int ConfigurationError = 2;
    public const int Cancelled = 130;
}

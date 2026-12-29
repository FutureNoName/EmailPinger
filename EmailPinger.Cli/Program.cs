using EmailPinger.Cli.Commands;

return await PingCommand.Create().Parse(args).InvokeAsync().ConfigureAwait(false);

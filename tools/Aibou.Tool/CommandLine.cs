using System.CommandLine;

namespace Aibou.Tool;

internal static class CommandLine
{
    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            // Tool failures are reported as one line below, not as System.CommandLine stack traces.
            ParseResult parseResult = CreateRootCommand().Parse(args);
            if (SessionOutput.TryWriteParseErrors(parseResult))
            {
                return 1;
            }
            return await parseResult.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false });
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"aibou: {exception.Message}");
            return 1;
        }
    }

    internal static RootCommand CreateRootCommand()
    {
        RootCommand root = new("Aibou game development tool");
        root.Subcommands.Add(DoctorCommand.Create());
        root.Subcommands.Add(PlayCommand.Create());
        foreach (Command command in SessionCommands.Create())
        {
            root.Subcommands.Add(command);
        }
        root.Subcommands.Add(ServeCommand.Create());
        root.Subcommands.Add(PublishCommand.Create());
        root.Subcommands.Add(CookCommand.Create());
        root.Subcommands.Add(WatchCommand.Create());
        root.Subcommands.Add(DeployCommand.Create());
        root.Subcommands.Add(BrowserSmokeCommand.Create());
        return root;
    }
}

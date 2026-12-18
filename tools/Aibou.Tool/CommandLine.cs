using System.CommandLine;

namespace Aibou.Tool;

internal static class CommandLine
{
    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            return await CreateRootCommand().Parse(args).InvokeAsync();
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
        root.Subcommands.Add(ServeCommand.Create());
        root.Subcommands.Add(PublishCommand.Create());
        root.Subcommands.Add(DeployCommand.Create());
        root.Subcommands.Add(BrowserSmokeCommand.Create());
        return root;
    }
}

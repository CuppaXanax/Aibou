using System.CommandLine;

namespace Aibou.Tool;

internal static class ToolOptions
{
    internal const int DefaultPort = 8080;

    public static Option<string?> Project() => new("--project");

    public static Option<string> Rid(string defaultValue = "win-x64") =>
        new("--rid")
        {
            DefaultValueFactory = _ => defaultValue
        };

    public static Option<int> Port(int defaultValue = DefaultPort) =>
        new("--port")
        {
            DefaultValueFactory = _ => defaultValue
        };
}

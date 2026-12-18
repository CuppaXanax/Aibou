using System.CommandLine;

namespace Aibou.Tool;

internal static class ToolOptions
{
    public static Option<string?> Project() => new("--project");

    public static Option<string> Rid(string defaultValue = "win-x64") =>
        new("--rid")
        {
            DefaultValueFactory = _ => defaultValue
        };

    public static Option<int> Port(int defaultValue = 8080) =>
        new("--port")
        {
            DefaultValueFactory = _ => defaultValue
        };
}

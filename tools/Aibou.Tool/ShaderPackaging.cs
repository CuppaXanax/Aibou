namespace Aibou.Tool;

internal static class ShaderPackaging
{
    public static async Task CaptureAsync(
        string projectName,
        string rid,
        string payload,
        string? executable = null)
    {
        if (rid == "browser-wasm")
        {
            await BrowserSmokeCommand.RunAsync(payload, capture: true);
            return;
        }

        executable ??= Path.Combine(payload, projectName + ".exe");
        string[] smokeArguments = ["--smoke", "--software", "--capture-shaders"];
        string runner = executable;
        if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            runner = "dotnet";
            smokeArguments = [executable, .. smokeArguments];
        }
        await ToolProcess.RunAsync(runner, smokeArguments, payload);

        string shaderArchive = Path.Combine(payload, "shaders.bin");
        if (!File.Exists(shaderArchive))
        {
            throw new InvalidDataException("Capture smoke run did not create shaders.bin.");
        }
    }
}

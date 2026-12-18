namespace Aibou.Tool;

internal static class ShaderPackaging
{
    public static async Task CaptureAsync(
        string project,
        string rid,
        string payload,
        string? executable = null)
    {
        if (rid == "browser-wasm")
        {
            await BrowserSmokeCommand.RunAsync(payload, capture: true);
            return;
        }

        executable ??= Path.Combine(payload, Path.GetFileNameWithoutExtension(project) + ".exe");
        string[] smokeArguments = ["--smoke", "--software", "--capture-shaders"];
        string runner = executable;
        if (executable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            runner = "dotnet";
            smokeArguments = [executable, .. smokeArguments];
        }

        // Players never ship DXC. Stage the SDK's compiler where the packaged resolver looks
        // (dxc\<arch> beside the host) for the capture pass only.
        string stagedDxc = Path.Combine(payload, "dxc");
        await StageDxcAsync(project, rid, stagedDxc);
        try
        {
            await ToolProcess.RunAsync(runner, smokeArguments, payload);
        }
        finally
        {
            Directory.Delete(stagedDxc, recursive: true);
        }

        string shaderArchive = Path.Combine(payload, "shaders.bin");
        if (!File.Exists(shaderArchive))
        {
            throw new InvalidDataException("Capture smoke run did not create shaders.bin.");
        }
    }

    private static async Task StageDxcAsync(string project, string rid, string destination)
    {
        string architecture = rid switch
        {
            "win-x64" => "x64",
            "win-arm64" => "arm64",
            _ => throw new ArgumentException($"No packaged DXC for RID '{rid}'.", nameof(rid))
        };
        string toolsDirectory = (await ToolProcess.CaptureAsync(
            "dotnet",
            ["msbuild", project, "-getProperty:AibouSdkToolsDirectory", "-p:RuntimeIdentifier=" + rid])).Trim();
        if (toolsDirectory.Length == 0)
        {
            throw new InvalidOperationException($"'{project}' does not use Aibou.Sdk; cannot locate DXC for shader capture.");
        }

        string source = Path.Combine(toolsDirectory, "dxc", architecture);
        if (!File.Exists(Path.Combine(source, "dxc.exe")))
        {
            throw new FileNotFoundException($"Aibou.Sdk DXC was not found at '{source}'. Restore the project and retry.");
        }

        string target = Path.Combine(destination, architecture);
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
    }
}
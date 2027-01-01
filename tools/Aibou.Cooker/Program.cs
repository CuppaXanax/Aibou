using System.Globalization;
using Aibou.Content.Importers;
using Aibou.Cooker;

const string usage = "Usage: Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web> [--configuration <Debug|Release>] [--dxc <path>] [--shader-assemblies <list-file>] [--graphics-backends <D3D12;Vulkan|Vulkan|WebGPU>] [--max-influences <integer >= 4|all>] [--jobs|-j <integer >= 1>]\n       Aibou.Cooker verify-package --package <dir>";
if (args.Length == 3 && args[0] == "verify-package" && args[1] == "--package" && !string.IsNullOrWhiteSpace(args[2]))
{
    try
    {
        ContentCooker.VerifyPackageOutput(args[2]);
        return 0;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"error AIBOU1099: {exception.Message}");
        return 1;
    }
}

if (!TryParse(args, out string? source, out string? output, out string? target, out string? configuration, out string? dxcPath, out string? shaderAssemblies, out string? graphicsBackends, out var skinning, out int jobs))
{
    Console.Error.WriteLine(usage);
    return 2;
}

// Shader compilers are separate processes, and reading their output needs threads beyond the ones waiting for them.
ThreadPool.GetMinThreads(out int workerThreads, out int completionThreads);
ThreadPool.SetMinThreads(Math.Max(workerThreads, Math.Min(jobs, 256) * 4), completionThreads);

try
{
    CookBuildResult result = await ContentCooker.BuildWithDiagnosticsAsync(
        source!,
        output!,
        target!,
        configuration!,
        dxcPath: dxcPath,
        skinning: skinning,
        shaderAssemblies: shaderAssemblies is null ? [] : File.ReadAllLines(shaderAssemblies),
        graphicsBackends: graphicsBackends?.Split(';', StringSplitOptions.None),
        jobCount: jobs);
    foreach (CookSkinningDiagnostic item in result.SkinningDiagnostics)
    {
        SkinInfluenceReductionDiagnostic diagnostic = item.Diagnostic;
        Console.Error.WriteLine(string.Format(
            CultureInfo.InvariantCulture,
            "{0}: warning AIBOU2001: Mesh '{1}' reduced skin influences on {2} vertices (maximum discarded weight {3:R}; total discarded weight {4:R}).",
            Path.GetFullPath(Path.Combine(source!, item.SourcePath)),
            diagnostic.MeshName,
            diagnostic.ReducedVertexCount,
            diagnostic.MaximumDiscardedWeight,
            diagnostic.TotalDiscardedWeight));
    }

    Console.WriteLine($"{result.Cooked} cooked, {result.Reused} reused for {target}. Runtime package: {Path.GetFullPath(Path.Combine(output!, "package"))}");
    return 0;
}
catch (Exception exception)
{
    if (exception is AssetCookDiagnosticsException diagnostics)
    {
        foreach (CookDiagnostic diagnostic in diagnostics.Diagnostics)
        {
            WriteDiagnostic(diagnostic);
        }
    }
    else if (exception is AssetCookException assetError)
    {
        WriteDiagnostic(assetError.Diagnostic);
    }
    else
    {
        Console.Error.WriteLine($"{Path.GetFullPath(source!)}: error AIBOU1099: {exception.Message}");
    }

    return 1;
}

void WriteDiagnostic(CookDiagnostic diagnostic)
{
    string fullPath = Path.GetFullPath(Path.Combine(source!, diagnostic.SourcePath));
    string location = diagnostic.Line > 0 && diagnostic.Column > 0
        ? $"({diagnostic.Line},{diagnostic.Column})"
        : string.Empty;
    Console.Error.WriteLine($"{fullPath}{location}: error AIBOU{diagnostic.Code:D4}: {diagnostic.Message}");
}

static bool TryParse(
    string[] args,
    out string? source,
    out string? output,
    out string? target,
    out string? configuration,
    out string? dxcPath,
    out string? shaderAssemblies,
    out string? graphicsBackends,
    out GltfSkinningOptions? skinning,
    out int jobs)
{
    jobs = Environment.ProcessorCount;
    skinning = null;
    source = null;
    output = null;
    target = null;
    configuration = "Release";
    dxcPath = null;
    shaderAssemblies = null;
    graphicsBackends = null;
    if (args.Length < 7 || args[0] != "cook")
    {
        return false;
    }

    var seen = new HashSet<string>(StringComparer.Ordinal);
    for (int i = 1; i < args.Length; i += 2)
    {
        string option = args[i] == "-j" ? "--jobs" : args[i];
        if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || !seen.Add(option))
        {
            return false;
        }

        string value = args[i + 1];
        switch (option)
        {
            case "--source":
                source = value;
                break;
            case "--output":
                output = value;
                break;
            case "--target" when value is "windows" or "linux" or "web":
                target = value;
                break;
            case "--configuration" when value is "Debug" or "Release":
                configuration = value;
                break;
            case "--dxc":
                dxcPath = value;
                break;
            case "--shader-assemblies":
                shaderAssemblies = value;
                break;
            case "--graphics-backends":
                graphicsBackends = value;
                break;
            case "--max-influences":
                int limit = int.MaxValue;
                if (value != "all" && (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit < 4))
                {
                    return false;
                }
                skinning = new GltfSkinningOptions { MaximumInfluences = limit };
                break;
            case "--jobs":
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out jobs) || jobs < 1)
                {
                    return false;
                }
                break;
            default:
                return false;
        }
    }

    return seen.Contains("--source") &&
        seen.Contains("--output") &&
        seen.Contains("--target");
}

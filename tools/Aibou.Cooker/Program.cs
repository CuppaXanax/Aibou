using Aibou.Cooker;

const string usage = "Usage: Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web> [--configuration <Debug|Release>]";
if (!TryParse(args, out string? source, out string? output, out string? target, out string? configuration))
{
    Console.Error.WriteLine(usage);
    return 2;
}

try
{
    (int cooked, int reused) = await ContentCooker.BuildAsync(source!, output!, target!, configuration!);
    Console.WriteLine($"{cooked} cooked, {reused} reused for {target}. Runtime package: {Path.GetFullPath(Path.Combine(output!, "package"))}");
    return 0;
}
catch (Exception exception)
{
    string fullPath = exception is AssetCookException assetError
        ? Path.GetFullPath(Path.Combine(source!, assetError.SourcePath))
        : Path.GetFullPath(source!);
    Console.Error.WriteLine($"{fullPath}: error AIBOU0001: {exception.Message}");
    return 1;
}

static bool TryParse(
    string[] args,
    out string? source,
    out string? output,
    out string? target,
    out string? configuration)
{
    source = null;
    output = null;
    target = null;
    configuration = "Release";
    if (args.Length < 7 || args[0] != "cook")
    {
        return false;
    }

    var seen = new HashSet<string>(StringComparer.Ordinal);
    for (int i = 1; i < args.Length; i += 2)
    {
        string option = args[i];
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
            default:
                return false;
        }
    }

    return seen.Contains("--source") &&
        seen.Contains("--output") &&
        seen.Contains("--target") &&
        seen.IsSubsetOf(["--source", "--output", "--target", "--configuration"]);
}

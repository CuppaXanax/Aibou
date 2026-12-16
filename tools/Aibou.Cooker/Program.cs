using Aibou.Cooker;

if (args is not ([_, _] or [_, _, "--no-compression"]) || args.Any(string.IsNullOrWhiteSpace))
{
    Console.Error.WriteLine("Usage: dotnet run --project tools\\Aibou.Cooker -- <ContentDirectory> <outputDirectory> [--no-compression]");
    return 2;
}

try
{
    var (cooked, reused) = await ContentCooker.BuildAsync(args[0], args[1], compress: args.Length == 2);
    Console.WriteLine($"{cooked} cooked, {reused} up to date. {Path.GetFullPath(args[1])}: content.pak, manifest.json");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Aibou.Cooker: {ex.Message}");
    return 1;
}

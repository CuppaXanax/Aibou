using Aibou.Cook;

if (args.Length != 2 || args.Any(string.IsNullOrWhiteSpace))
{
    Console.Error.WriteLine("Usage: dotnet run --project tools\\Aibou.Cook -- <ContentDirectory> <outputDirectory>");
    return 2;
}

try
{
    var (cooked, reused) = await ContentCooker.BuildAsync(args[0], args[1]);
    Console.WriteLine($"{cooked} cooked, {reused} up to date. {Path.GetFullPath(args[1])}: content.pak, manifest.json");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Aibou.Cook: {ex.Message}");
    return 1;
}

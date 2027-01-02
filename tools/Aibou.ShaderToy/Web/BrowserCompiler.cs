using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Aibou.ShaderToy.Compiler;

internal sealed partial class BrowserCompiler : IShaderCompilerService
{
    [JSImport("validate", "shaderToy")]
    internal static partial Task Validate([JSMarshalAs<JSType.Function>] Action create);
    [JSImport("restore", "shaderToy")]
    internal static partial string? Restore();
    [JSImport("store", "shaderToy")]
    internal static partial void Store(string source);
    [JSImport("capture", "shaderToy")]
    internal static partial Task Capture(int handle);
    [JSImport("readRed", "shaderToy")]
    internal static partial Task<int> ReadRed(int handle);
    [JSImport("fullscreen", "shaderToy")]
    internal static partial void Fullscreen();
    [JSImport("verify", "shaderToy")]
    internal static partial bool Verify();
    [JSImport("quarantined", "shaderToy")]
    internal static partial bool Quarantined();
    [JSImport("options", "shaderToy")]
    internal static partial string[] Options();

    [JSImport("compile", "shaderToy")]
    private static partial Task<string> CompileInWorker(string text);
    [JSImport("cancelDebounce", "shaderToy")]
    private static partial void CancelDebounce();

    public async Task<ShaderCompilation> CompileAsync(string text, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        using (var reader = new BinaryReader(typeof(BrowserCompiler).Assembly.GetManifestResourceStream("Gallery.bin")!))
        {
            while (reader.BaseStream.Position < reader.BaseStream.Length)
            {
                bool match = reader.ReadString() == text;
                int length = reader.ReadInt32();
                if (match)
                {
                    Console.WriteLine("Using bundled shader");
                    return JsonSerializer.Deserialize(reader.ReadBytes(length), CompilationJson.Default.ShaderCompilation)!;
                }
                reader.BaseStream.Position += length;
            }
        }
        using var registration = cancellation.Register(CancelDebounce);
        string json = await CompileInWorker(text);
        cancellation.ThrowIfCancellationRequested();
        return JsonSerializer.Deserialize(json, CompilationJson.Default.ShaderCompilation)!;
    }

    [JSExport]
    public static string Translate(string text) =>
        JsonSerializer.Serialize(ShaderCompilerService.Compile(text), CompilationJson.Default.ShaderCompilation);
}

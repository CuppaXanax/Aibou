using System.Text.Json;
using Aibou.ShaderToy;
using Aibou.ShaderToy.Compiler;

using var output = new BinaryWriter(File.Create(args[0]));
foreach (var item in GalleryItem.Load(strict: true))
{
    var source = item.Document.Source;
    var compilation = ShaderCompilerService.Compile(source);
    if (!compilation.Success)
    {
        throw new InvalidDataException($"{item.Name}: {compilation.Problems[0]}");
    }
    // The source itself is the key, never a filename or a user-supplied title.
    output.Write(source);
    var data = JsonSerializer.SerializeToUtf8Bytes(compilation, CompilationJson.Default.ShaderCompilation);
    if (item.Name == "Aurora")
    {
        File.WriteAllBytes(args[1], data);
    }
    output.Write(data.Length);
    output.Write(data);
}

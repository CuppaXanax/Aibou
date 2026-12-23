using Aibou.Core.Hosting;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Shaders;

static string? ReadSource(GeneratedShaderModule module) =>
    module.GetArtifact(ShaderLanguage.Hlsl)?.Source;

static RhiShaderBinding DuplicatePhysicalBinding() => new();

static ShaderPermutationKey ChooseRuntimeVariant() => new(0u, 0);

static AibouHostBuilder RegisterCompiler(AibouHostBuilder builder, IShaderCompiler compiler) =>
    builder.AddSingleton<IShaderCompiler>(_ => compiler);

Console.WriteLine(nameof(ReadSource));
Console.WriteLine(nameof(DuplicatePhysicalBinding));
Console.WriteLine(nameof(ChooseRuntimeVariant));
Console.WriteLine(nameof(RegisterCompiler));

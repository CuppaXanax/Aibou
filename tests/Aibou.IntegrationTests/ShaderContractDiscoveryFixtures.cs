using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("DiscoveryTemplate", Template = true)]
internal static partial class DiscoveryTemplateShader
{
    [ShaderEntry(ShaderStageKind.Pixel)]
    public static Float4 MainPS() => new(1.0f, 1.0f, 1.0f, 1.0f);
}

[ShaderModule("Discovery/LibraryInclude")]
internal static partial class DiscoveryLibraryInclude
{
    public static float Add(float left, float right) => left + right;
}

[ShaderModule]
internal static partial class DiscoveryInlineLibrary
{
    public static float Multiply(float left, float right) => left * right;
}

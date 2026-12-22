using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("DesktopOnlyCook", RequiredFeatures = ShaderFeature.WaveOperations)]
internal static partial class DesktopOnlyCookShader
{
    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(1)]
    public static void MainCS() { }
}

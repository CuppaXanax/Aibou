using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Aibou.Audio;
using Aibou.Audio.WebAudio;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Hosting;
using Aibou.Levels;
using Aibou.Physics;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Enforces platform-isolation boundaries so core engine and Web/WebGPU assemblies never take transitive or direct dependencies on Windows or Direct3D 12.
/// </summary>
public sealed class PlatformBoundaryGuardrailTests
{
    private static readonly string[] ForbiddenWindowsAssemblies =
    [
        "Aibou.Platform.Windows",
        "Aibou.RHI.D3D12",
        "Aibou.Audio.XAudio2",
        "TerraFX.Interop.Windows"
    ];

    [Theory]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The test intentionally inspects compiled assembly references to enforce platform layering.")]
    [InlineData(typeof(AibouHostBuilder))]
    [InlineData(typeof(IRHIDevice))]
    [InlineData(typeof(ClusterDagBuilder))]
    [InlineData(typeof(RendererSubsystem))]
    [InlineData(typeof(Aibou.Shaders.Float4))]
    [InlineData(typeof(Aibou.World.EntityWorld))]
    [InlineData(typeof(Aibou.World.WorldRenderingHostExtensions))]
    [InlineData(typeof(IPhysicsWorld3D))]
    [InlineData(typeof(LevelLoader))]
    [InlineData(typeof(Collider3DFeature))]
    [InlineData(typeof(ModelFeature))]
    [InlineData(typeof(IAudioDevice))]
    [InlineData(typeof(WebAudioDevice))]
    [InlineData(typeof(WebPlatformSubsystem))]
    [InlineData(typeof(WebGpuRHIDevice))]
    public void PlatformNeutralAndWebAssemblies_MustNotReferenceWindowsOrD3D12(Type anchorType)
    {
        Assembly assembly = anchorType.Assembly;
        string[] referenced = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();

        foreach (string forbidden in ForbiddenWindowsAssemblies)
        {
            Assert.DoesNotContain(forbidden, referenced);
        }
    }
}

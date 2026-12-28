using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Provides path-tracing services associated with a renderer.</summary>
public static class RendererSubsystemExtensions
{
    /// <summary>Creates a caller-owned acceleration structure using the renderer's device and shader service.</summary>
    public static IRayScene CreateRayScene(
        this RendererSubsystem renderer,
        ReadOnlySpan<RayTriangle> triangles,
        RayBackend requested,
        out string? fallbackReason)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        fallbackReason = null;
        if (requested == RayBackend.Cpu)
        {
            return new CpuRayScene(triangles);
        }
        if (requested is not (RayBackend.PreferHardware or RayBackend.Hardware))
        {
            throw new ArgumentOutOfRangeException(nameof(requested));
        }

        RHIDeviceCapabilities caps = renderer.EffectiveCapabilities;
        if (!caps.SupportsRayTracing || renderer.RHIDevice is not IRHIRayTracingRefitCapability)
        {
            fallbackReason = $"{renderer.RHIDevice.BackendName} on {caps.AdapterName} does not support refittable inline ray queries.";
        }
        else if (caps.BindlessTier < 1 || caps.ShaderModelMajor < 6 ||
                 caps.ShaderModelMajor == 6 && caps.ShaderModelMinor < 6)
        {
            fallbackReason = "Hardware ray queries require bindless resources and Shader Model 6.6.";
        }
        else if (renderer.Compiler is null)
        {
            fallbackReason = "Hardware ray queries require a shader compiler or archive.";
        }
        else
        {
            return new HardwareRayScene(renderer.RHIDevice, renderer.Compiler, triangles);
        }

        if (requested == RayBackend.Hardware)
        {
            throw new NotSupportedException(fallbackReason);
        }
        return new CpuRayScene(triangles);
    }

    /// <summary>Creates a caller-owned GPU reference renderer using this device and its live or packaged shaders.</summary>
    public static PathTracer CreateGpuPathTracer(
        this RendererSubsystem renderer,
        PathScene scene,
        PathCamera camera,
        int width,
        int height,
        int maxBounces = 4,
        uint seed = 1)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        RHIDeviceCapabilities capabilities = renderer.EffectiveCapabilities;
        if (!capabilities.SupportsRayTracing || renderer.RHIDevice is not IRHIRayTracingCapability ||
            capabilities.BindlessTier < 1 || capabilities.ShaderModelMajor < 6 ||
            capabilities.ShaderModelMajor == 6 && capabilities.ShaderModelMinor < 6)
        {
            throw new NotSupportedException("The effective renderer capabilities do not support GPU path tracing.");
        }
        return new PathTracer(renderer.RHIDevice,
            renderer.Compiler ?? throw new NotSupportedException("A shader compiler or archive is required."),
            scene, camera, width, height, maxBounces, seed);
    }

    /// <summary>Gets the selected dynamic-lighting path or the default state when the feature is not registered.</summary>
    public static DynamicLightingRuntimePath GetDynamicLightingRuntimePath(this RendererSubsystem renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        RendererOptions options = renderer.Options;
        if (!options.EnableDynamicLighting)
        {
            return DynamicLightingRuntimePath.Disabled;
        }

        RHIDeviceCapabilities capabilities = renderer.EffectiveCapabilities;
        bool supported = capabilities.ShaderTarget.IsHlsl && capabilities.BindlessTier > 0 &&
            (capabilities.ShaderModelMajor > 6 ||
             capabilities.ShaderModelMajor == 6 && capabilities.ShaderModelMinor >= 6) &&
            renderer.Compiler is not null;
        if (!supported)
        {
            return DynamicLightingRuntimePath.RasterLightingFallback;
        }
        bool rayQueries = !options.ForceDynamicLightingComputeTraversalForTests &&
            capabilities.SupportsRayTracing && renderer.RHIDevice is IRHIRayTracingCapability;
        return rayQueries
            ? DynamicLightingRuntimePath.GpuPathTracing
            : DynamicLightingRuntimePath.GpuComputeTraversal;
    }

    /// <summary>Gets ray-scene diagnostics from the registered path-tracing feature.</summary>
    public static RaySceneDiagnostics GetRaySceneDiagnostics(this RendererSubsystem renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.GetFeature<PathTracingRendererFeature>()?.RaySceneDiagnostics ?? default;
    }
}

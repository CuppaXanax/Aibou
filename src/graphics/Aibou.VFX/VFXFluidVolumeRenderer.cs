using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.RHI;
using Aibou.Shaders;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>Raymarches a 3D visual fluid field through a world-space axis-aligned bounding box.</summary>
public static class VFXFluidVolumeRenderer
{
    /// <summary>Validates a non-empty finite world-space volume and the supported raymarch step range.</summary>
    public static void ValidateBoundsAndSteps(Vector3 boundsMin, Vector3 boundsMax, int stepCount)
    {
        Vector3 extent = boundsMax - boundsMin;
        if (!IsFinite(boundsMin) || !IsFinite(boundsMax) || !IsFinite(extent)
            || extent.X <= 0f || extent.Y <= 0f || extent.Z <= 0f)
        {
            throw new ArgumentException("Volume bounds must be finite and have positive extent on every axis.");
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(stepCount, 8);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stepCount, 128);
    }

    /// <summary>Draws a volumetric fluid using the supplied view, scene lighting, and optional linear depth texture.</summary>
    public static void Draw(IRHICommandList commands, GpuVFXFluid fluid, RHIPipelineHandle pipeline,
        Vector3 boundsMin, Vector3 boundsMax, in Matrix4x4 viewProjection, Vector3 cameraPosition,
        Vector3 cameraForward, VFXSceneLighting lighting, uint targetWidth, uint targetHeight,
        RHITextureHandle normalDepth = default, int stepCount = 64, float extinction = 1f,
        float densityScale = 1f, float shadowDistance = 0.15f)
    {
        ArgumentNullException.ThrowIfNull(fluid);
        fluid.DrawVolume(commands, pipeline, boundsMin, boundsMax, viewProjection, cameraPosition,
            cameraForward, lighting, targetWidth, targetHeight, normalDepth, stepCount,
            extinction, densityScale, shadowDistance);
    }

    internal static void DrawCore(IRHICommandList commands, GpuVFXFluid fluid, RHIPipelineHandle pipeline,
        Vector3 boundsMin, Vector3 boundsMax, in Matrix4x4 viewProjection, Vector3 cameraPosition,
        Vector3 cameraForward, VFXSceneLighting lighting, uint targetWidth, uint targetHeight,
        RHITextureHandle normalDepth, int stepCount, float extinction,
        float densityScale, float shadowDistance)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(fluid);
        ValidateBoundsAndSteps(boundsMin, boundsMax, stepCount);
        if (fluid.Depth <= 1)
        {
            throw new ArgumentException("Volumetric raymarching requires a fluid with Depth greater than one.", nameof(fluid));
        }
        if (!pipeline.IsValid)
        {
            throw new ArgumentException("A fluid volume graphics pipeline is required.", nameof(pipeline));
        }
        if (targetWidth == 0 || targetHeight == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetWidth), "Render target dimensions must be positive.");
        }
        if (!IsFinite(cameraPosition) || !IsFinite(cameraForward) || cameraForward.LengthSquared() < 1e-8f)
        {
            throw new ArgumentException("Camera position and forward direction must be finite and forward must be non-zero.");
        }
        if (!float.IsFinite(extinction) || extinction <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(extinction));
        }
        if (!float.IsFinite(densityScale) || densityScale <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(densityScale));
        }
        if (!float.IsFinite(shadowDistance) || shadowDistance < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(shadowDistance));
        }
        if (!Matrix4x4.Invert(viewProjection, out Matrix4x4 inverseViewProjection))
        {
            throw new ArgumentException("View-projection matrix must be invertible.", nameof(viewProjection));
        }

        var constants = new VFXFluidVolumeShader.VolumeConstants
        {
            GridAndKind = new UInt4((uint)fluid.Width, (uint)fluid.Height, (uint)fluid.Depth, (uint)fluid.Kind),
            ViewProjectionInverseX = PackColumn(inverseViewProjection.M11, inverseViewProjection.M21,
                inverseViewProjection.M31, inverseViewProjection.M41),
            ViewProjectionInverseY = PackColumn(inverseViewProjection.M12, inverseViewProjection.M22,
                inverseViewProjection.M32, inverseViewProjection.M42),
            ViewProjectionInverseZ = PackColumn(inverseViewProjection.M13, inverseViewProjection.M23,
                inverseViewProjection.M33, inverseViewProjection.M43),
            ViewProjectionInverseW = PackColumn(inverseViewProjection.M14, inverseViewProjection.M24,
                inverseViewProjection.M34, inverseViewProjection.M44),
            CameraPositionAndSteps = new Float4(Pack(cameraPosition), stepCount),
            CameraForwardAndDepth = new Float4(Pack(Vector3.Normalize(cameraForward)), normalDepth.IsValid ? 1f : 0f),
            BoundsMin = new Float4(Pack(boundsMin), 0f),
            BoundsMax = new Float4(Pack(boundsMax), 0f),
            ExtinctionDensityGain = new Float4(extinction, densityScale, 1f, shadowDistance),
            SunDirection = new Float4(Pack(SafeNormalize(lighting.SunDirection, Vector3.UnitY)), 0f),
            SunColor = new Float4(Pack(lighting.SunColor), 0f),
            Ambient = new Float4(Pack(lighting.Ambient), 0f),
            TargetSize = new UInt4(targetWidth, targetHeight, 0, 0)
        };

        commands.SetPipeline(pipeline);
        commands.SetShaderConstants(0, 0,
            MemoryMarshal.Cast<VFXFluidVolumeShader.VolumeConstants, uint>(
                MemoryMarshal.CreateReadOnlySpan(ref constants, 1)));
        fluid.Field.BindCurrent(commands, 0, 1);
        if (normalDepth.IsValid)
        {
            commands.SetShaderTexture(0, 2, normalDepth);
        }
        commands.DrawInstanced(3, 1);
    }

    private static Float4 PackColumn(float x, float y, float z, float w) => new(x, y, z, w);
    private static Float3 Pack(Vector3 value) => new(value.X, value.Y, value.Z);
    private static Vector3 SafeNormalize(Vector3 value, Vector3 fallback) =>
        value.LengthSquared() > 1e-8f ? Vector3.Normalize(value) : fallback;
    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}

using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;

namespace Aibou.Rendering.Reference;

/// <summary>Writes the triangle, material and emitter tables that the path tracing shader reads.</summary>
internal static class PathSceneData
{
    internal static int EmitterOffset(PathScene scene) => checked(
        scene.Triangles.Length * (int)PathSurfaceModule.TriangleStride +
        scene.MaterialEntries.Length * (int)PathSurfaceModule.MaterialStride);

    internal static int VectorCount(PathScene scene) => checked(EmitterOffset(scene) + scene.Emitters.Length);

    /// <summary>Validates that the GPU can represent every surface in the scene.</summary>
    internal static void Validate(PathScene scene)
    {
        ReadOnlySpan<PathMaterialEntry> entries = scene.MaterialEntries;
        foreach (ref readonly PathMaterialEntry entry in entries)
        {
            PathMaterial material = entry.Material;
            if (entry.CpuOnlyCoverage)
            {
                throw new NotSupportedException(
                    $"Path material {material.MaterialId} takes its coverage from a texture that has no GPU counterpart.");
            }
            if (!IsFiniteNonNegative(material.BaseColor) || !IsFiniteNonNegative(material.Emission) ||
                !(material.Metallic is >= 0f and <= 1f) || !(material.Roughness is >= 0f and <= 1f))
            {
                throw new ArgumentException($"Path material {material.MaterialId} has invalid values.", nameof(scene));
            }
        }

        ReadOnlySpan<RayTriangle> triangles = scene.Triangles;
        for (int i = 0; i < triangles.Length; i++)
        {
            ref readonly RayTriangle triangle = ref triangles[i];
            triangle.Validate();
            if (triangle.A.Color.W != 1f || triangle.B.Color.W != 1f || triangle.C.Color.W != 1f)
            {
                throw new NotSupportedException($"GPU path tracing does not support vertex alpha; triangle {i} uses it.");
            }
        }
    }

    internal static void WriteTriangles(Span<Vector4> data, PathScene scene)
    {
        ReadOnlySpan<RayTriangle> triangles = scene.Triangles;
        ReadOnlySpan<PathMaterialEntry> entries = scene.MaterialEntries;
        const int stride = (int)PathSurfaceModule.TriangleStride;
        for (int i = 0; i < triangles.Length; i++)
        {
            int material = scene.MaterialIndex(i);
            PathTrianglePacking.PackTriangle(data.Slice(i * stride, stride), in triangles[i], material, entries[material].NeedsCoverage);
        }

        ReadOnlySpan<int> emitters = scene.Emitters;
        int emitterOffset = EmitterOffset(scene);
        for (int i = 0; i < emitters.Length; i++)
        {
            data[emitterOffset + i] = new Vector4(emitters[i], 0f, 0f, 0f);
        }
    }

    internal static void WriteMaterials(Span<Vector4> data, PathScene scene, PathTextureSet textures, GpuResourceUploader? uploader)
    {
        ReadOnlySpan<PathMaterialEntry> entries = scene.MaterialEntries;
        const int stride = (int)PathSurfaceModule.MaterialStride;
        int offset = scene.Triangles.Length * (int)PathSurfaceModule.TriangleStride;
        for (int i = 0; i < entries.Length; i++)
        {
            PathTrianglePacking.PackMaterial(
                data.Slice(offset + i * stride, stride), in entries[i], textures.Resolve(entries[i].Material, uploader));
        }
    }

    private static bool IsFiniteNonNegative(Vector3 value) =>
        value.X >= 0f && value.Y >= 0f && value.Z >= 0f && float.IsFinite(value.X + value.Y + value.Z);
}
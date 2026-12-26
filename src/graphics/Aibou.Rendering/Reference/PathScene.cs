using System.Numerics;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Reference;

/// <summary>Immutable world-space transport inputs. Instance and primitive IDs identify each triangle.</summary>
public sealed class PathScene
{
    private readonly RayTriangle[] _triangles;
    private readonly PathMaterial[] _materials;
    private readonly int[] _emitters;
    private readonly Dictionary<(uint Instance, uint Primitive), int> _indices;

    /// <summary>Copies the geometry and resolves material IDs. The environment is uniform linear radiance.</summary>
    public PathScene(ReadOnlySpan<RayTriangle> triangles, ReadOnlySpan<PathMaterial> materials, Vector3 environment)
    {
        ValidateColor(environment, float.MaxValue);
        Environment = environment;
        var table = new Dictionary<uint, PathMaterial>(materials.Length);
        foreach (ref readonly PathMaterial material in materials)
        {
            ValidateColor(material.BaseColor, 1f);
            ValidateColor(material.Emission, float.MaxValue);
            if (material.Roughness is not (>= 0.1f and <= 1f) || material.Metallic is not (>= 0f and <= 1f))
            {
                throw new ArgumentException("Roughness must be in [0.1, 1] and metallic in [0, 1].", nameof(materials));
            }

            table.Add(material.MaterialId, material);
        }

        _triangles = triangles.ToArray();
        _materials = new PathMaterial[triangles.Length];
        _indices = new(triangles.Length);
        List<int> emitters = [];
        var hash = new PathFingerprint();
        hash.Add(environment);
        hash.Add((uint)triangles.Length);
        var textures = new Dictionary<RayAlphaTexture, ulong>();
        for (int i = 0; i < triangles.Length; i++)
        {
            ref readonly RayTriangle triangle = ref _triangles[i];
            triangle.Validate();
            _indices.Add((triangle.InstanceId, triangle.PrimitiveIndex), i);
            if (!table.TryGetValue(triangle.Surface.MaterialId, out PathMaterial material))
            {
                throw new ArgumentException($"Missing path material {triangle.Surface.MaterialId}.", nameof(materials));
            }

            if (material.CharacterSurface is { Kind: CharacterSurfaceKind.Layered or CharacterSurfaceKind.Anisotropic } surface)
            {
                // The compact GPU triangle has no tangent stream. Express the mean brush direction
                // relative to the shared stable BSDF basis once, before CPU/GPU transport diverges.
                var profile = surface.PhysicalProfile;
                profile.Rotation = MathF.IEEERemainder(profile.Rotation + BrushRotation(triangle), MathF.PI);
                material = material with { CharacterSurface = surface with { PhysicalProfile = profile } };
            }
            _materials[i] = material;
            if (material.Emission != Vector3.Zero)
            {
                if (triangle.Surface.AlphaCutoff > 0f)
                {
                    throw new NotSupportedException("Cutout emitters require a coverage-aware light sampler.");
                }

                Vector3 cross = Vector3.Cross(triangle.B.Position - triangle.A.Position, triangle.C.Position - triangle.A.Position);
                if (cross.LengthSquared() > 1e-20f)
                {
                    emitters.Add(i);
                }
            }

            hash.Add(triangle.InstanceId);
            hash.Add(triangle.PrimitiveIndex);
            hash.Add(triangle.A);
            hash.Add(triangle.B);
            hash.Add(triangle.C);
            hash.Add(triangle.Surface.TwoSided ? 1u : 0u);
            hash.Add(triangle.Surface.Alpha);
            hash.Add(triangle.Surface.AlphaCutoff);
            ulong textureHash = 0;
            if (triangle.Surface.Texture is { } texture && !textures.TryGetValue(texture, out textureHash))
            {
                var pixels = new PathFingerprint();
                pixels.Add((uint)texture.Width);
                pixels.Add((uint)texture.Height);
                foreach (float alpha in texture.BasePixels)
                {
                    pixels.Add(alpha);
                }

                textureHash = pixels.Value;
                textures.Add(texture, textureHash);
            }

            hash.Add(textureHash);
            hash.Add(material.MaterialId);
            hash.Add(material.BaseColor);
            hash.Add(material.Metallic);
            hash.Add(material.Roughness);
            hash.Add(material.Emission);
            if (material.CharacterSurface is { } descriptor)
            {
                var packed = PathTrianglePacking.PackCharacterData(descriptor);
                hash.Add(packed.x);
                hash.Add(packed.y);
                hash.Add(packed.z);
                hash.Add(packed.w);
                hash.Add(descriptor.IndirectScale);
            }
        }

        _emitters = emitters.ToArray();
        Fingerprint = hash.Value;
    }

    /// <summary>Gets the immutable posed geometry in acceleration structure order.</summary>
    public ReadOnlySpan<RayTriangle> Triangles => _triangles;

    /// <summary>Gets the radiance returned by rays that leave the scene.</summary>
    public Vector3 Environment { get; }

    internal ulong Fingerprint { get; }
    internal ReadOnlySpan<int> Emitters => _emitters;
    internal int IndexOf(uint instanceId, uint primitiveIndex) => _indices[(instanceId, primitiveIndex)];
    internal PathMaterial Material(int triangleIndex) => _materials[triangleIndex];

    private static float BrushRotation(in RayTriangle triangle)
    {
        Vector3 normal = triangle.A.Normal + triangle.B.Normal + triangle.C.Normal;
        if (normal.LengthSquared() < 1e-8f)
        {
            return 0f;
        }
        normal = Vector3.Normalize(normal);
        Vector3 axis = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX, normal));
        Vector4 sum = triangle.A.Tangent + triangle.B.Tangent + triangle.C.Tangent;
        Vector3 tangent = new(sum.X, sum.Y, sum.Z);
        return MathF.Atan2(Vector3.Dot(tangent, Vector3.Cross(normal, axis)), Vector3.Dot(tangent, axis));
    }

    private static void ValidateColor(Vector3 color, float limit)
    {
        if (!(color.X >= 0f && color.X <= limit && color.Y >= 0f && color.Y <= limit && color.Z >= 0f && color.Z <= limit))
        {
            throw new ArgumentOutOfRangeException(nameof(color), "Expected finite nonnegative linear RGB in the supported range.");
        }
    }
}

using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Rendering.Rays;

/// <summary>Extracts full-resolution mesh triangles for CPU ray tracing.</summary>
public static class RayGeometry
{
    /// <summary>
    /// Writes indexed source triangles in their original order, preserving each source triangle's primitive index.
    /// </summary>
    /// <param name="mesh">The source mesh.</param>
    /// <param name="world">The mesh-to-world transform.</param>
    /// <param name="instanceId">The instance identifier stored on each output triangle.</param>
    /// <param name="surface">The surface stored on each output triangle.</param>
    /// <param name="destination">Storage for the resulting triangles.</param>
    /// <param name="posedVertices">Optional current-pose vertices, matching the mesh vertex count.</param>
    /// <returns>The number of triangles written.</returns>
    /// <exception cref="ArgumentException">The transform or destination is invalid.</exception>
    /// <exception cref="InvalidDataException">The mesh contains malformed indices or vertex data.</exception>
    public static int WriteTriangles(
        AibouMesh mesh,
        in Matrix4x4 world,
        uint instanceId,
        in RaySurface surface,
        Span<RayTriangle> destination,
        ReadOnlySpan<AibouVertex> posedVertices = default)
    {
        ArgumentNullException.ThrowIfNull(mesh);

        if (mesh.Indices.Length % 3 != 0)
        {
            throw new InvalidDataException("Mesh indices must contain complete triangles.");
        }
        if (!posedVertices.IsEmpty && posedVertices.Length != mesh.Vertices.Length)
        {
            throw new ArgumentException("Posed vertices must be empty or match the mesh vertex count.", nameof(posedVertices));
        }
        if (!(surface.Alpha is >= 0f and <= 1f && surface.AlphaCutoff is >= 0f and <= 1f))
        {
            throw new ArgumentException("Surface alpha and cutoff must be finite values in [0, 1].", nameof(surface));
        }

        int triangleCount = TriangleCount(mesh);
        if (destination.Length < triangleCount)
        {
            throw new ArgumentException("Destination must hold every source triangle.", nameof(destination));
        }
        if (!IsFinite(world) || !Matrix4x4.Invert(world, out Matrix4x4 inverse) || !IsFinite(inverse))
        {
            throw new ArgumentException("World transform must be finite and invertible.", nameof(world));
        }

        Matrix4x4 normalTransform = Matrix4x4.Transpose(inverse);
        float determinant = world.GetDeterminant();
        if (!float.IsFinite(determinant) || determinant == 0f)
        {
            throw new ArgumentException("World transform must have a finite non-zero determinant.", nameof(world));
        }
        float parity = determinant < 0f ? -1f : 1f;
        ReadOnlySpan<AibouVertex> vertices = posedVertices.IsEmpty ? mesh.Vertices : posedVertices;

        for (int triangleIndex = 0; triangleIndex < triangleCount; triangleIndex++)
        {
            int indexOffset = triangleIndex * 3;
            uint indexA = mesh.Indices[indexOffset];
            uint indexB = mesh.Indices[indexOffset + 1];
            uint indexC = mesh.Indices[indexOffset + 2];
            if (indexA >= (uint)vertices.Length || indexB >= (uint)vertices.Length || indexC >= (uint)vertices.Length)
            {
                throw new InvalidDataException($"Triangle {triangleIndex} references a vertex outside the mesh.");
            }

            RayVertex a = TransformVertex(vertices[(int)indexA], world, normalTransform, parity);
            RayVertex b = TransformVertex(vertices[(int)indexB], world, normalTransform, parity);
            RayVertex c = TransformVertex(vertices[(int)indexC], world, normalTransform, parity);
            destination[triangleIndex] = new RayTriangle(instanceId, (uint)triangleIndex, a, b, c, surface);
        }

        return triangleCount;
    }

    /// <summary>Counts the triangles of the most detailed level, excluding the coarser levels that share the index buffer.</summary>
    internal static int TriangleCount(AibouMesh mesh) =>
        (mesh.Lods.Length > 0 ? checked((int)mesh.Lods[0].IndexCount) : mesh.Indices.Length) / 3;

    private static RayVertex TransformVertex(AibouVertex vertex, Matrix4x4 world, Matrix4x4 normalTransform, float parity)
    {
        if (!IsFinite(vertex.Position) || !IsFinite(vertex.Normal) || !IsFinite(vertex.Tangent) ||
            !IsFinite(vertex.TexCoord) || !IsFinite(vertex.Color))
        {
            throw new InvalidDataException("Mesh vertices must contain finite position, normal, tangent, UV, and color values.");
        }

        Vector3 position = Vector3.Transform(vertex.Position, world);
        Vector3 normal = NormalizeOrZero(Vector3.TransformNormal(vertex.Normal, normalTransform));
        Vector3 tangent = NormalizeOrZero(Vector3.TransformNormal(new Vector3(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z), world));
        if (!IsFinite(position) || !IsFinite(normal) || !IsFinite(tangent))
        {
            throw new InvalidDataException("Transform produced non-finite vertex data.");
        }

        return new RayVertex(
            position,
            normal,
            new Vector4(tangent, vertex.Tangent.W * parity),
            vertex.TexCoord,
            vertex.Color);
    }

    private static Vector3 NormalizeOrZero(Vector3 value)
    {
        float lengthSquared = value.LengthSquared();
        return lengthSquared > 1e-20f && float.IsFinite(lengthSquared)
            ? value / MathF.Sqrt(lengthSquared)
            : Vector3.Zero;
    }

    private static bool IsFinite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
    private static bool IsFinite(Vector3 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    private static bool IsFinite(Vector4 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);

    private static bool IsFinite(Matrix4x4 value) =>
        float.IsFinite(value.M11) && float.IsFinite(value.M12) && float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
        float.IsFinite(value.M21) && float.IsFinite(value.M22) && float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
        float.IsFinite(value.M31) && float.IsFinite(value.M32) && float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
        float.IsFinite(value.M41) && float.IsFinite(value.M42) && float.IsFinite(value.M43) && float.IsFinite(value.M44);
}

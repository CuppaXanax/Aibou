using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;

namespace Aibou.Rendering.Rays;

/// <summary>Evaluates current mesh deformation into caller-owned CPU vertex storage.</summary>
public static class RayGeometryPose
{
    /// <summary>
    /// Writes current-pose vertices by applying the frame's morph weights followed by linear blend skinning.
    /// </summary>
    /// <remarks>
    /// This follows the renderer's current-frame convention: morphs precede skinning, skin matrices blend without
    /// weight renormalization, and packed influences supplement the four inline influences.
    /// </remarks>
    /// <param name="mesh">Mesh containing the source vertices and deformation data.</param>
    /// <param name="deformation">Current bone matrices and morph weights.</param>
    /// <param name="destination">Caller-owned storage for at least one vertex per source vertex.</param>
    public static void WritePosedVertices(
        AibouMesh mesh,
        in DeformationFrameData deformation,
        Span<AibouVertex> destination)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (destination.Length < mesh.Vertices.Length)
        {
            throw new ArgumentException("Destination must hold every mesh vertex.", nameof(destination));
        }

        mesh.ValidateSkinInfluences();
        ReadOnlySpan<Matrix4x4> bones = deformation.CurrentBoneMatrices;
        ReadOnlySpan<float> morphWeights = deformation.CurrentMorphWeights;
        ValidateMatrices(bones);
        int targetCount = Math.Min(mesh.MorphTargets.Length, morphWeights.Length);

        mesh.Vertices.AsSpan().CopyTo(destination);
        for (int vertexIndex = 0; vertexIndex < mesh.Vertices.Length; vertexIndex++)
        {
            AibouVertex vertex = destination[vertexIndex];
            Vector3 position = vertex.Position;
            Vector3 normal = vertex.Normal;

            for (int targetIndex = 0; targetIndex < targetCount; targetIndex++)
            {
                float weight = morphWeights[targetIndex];
                if (!float.IsFinite(weight))
                {
                    throw new InvalidDataException("Morph weights must be finite.");
                }

                AibouMorphTarget target = mesh.MorphTargets[targetIndex];
                if (target.PositionDeltas is null || target.NormalDeltas is null)
                {
                    throw new InvalidDataException("Morph target delta arrays cannot be null.");
                }
                if (vertexIndex < target.PositionDeltas.Length)
                {
                    Vector3 delta = target.PositionDeltas[vertexIndex];
                    EnsureFinite(delta, "Morph position deltas must be finite.");
                    position += delta * weight;
                }
                if (vertexIndex < target.NormalDeltas.Length)
                {
                    Vector3 delta = target.NormalDeltas[vertexIndex];
                    EnsureFinite(delta, "Morph normal deltas must be finite.");
                    normal += delta * weight;
                }
            }

            if (bones.Length > 0)
            {
                Matrix4x4 skin = default;
                skin = AddInfluence(skin, vertex.BoneIndex0, vertex.BoneWeights.X, bones);
                skin = AddInfluence(skin, vertex.BoneIndex1, vertex.BoneWeights.Y, bones);
                skin = AddInfluence(skin, vertex.BoneIndex2, vertex.BoneWeights.Z, bones);
                skin = AddInfluence(skin, vertex.BoneIndex3, vertex.BoneWeights.W, bones);
                if (mesh.SkinInfluenceRanges.Length > 0)
                {
                    AibouSkinInfluenceRange range = mesh.SkinInfluenceRanges[vertexIndex];
                    for (uint i = 0; i < range.Count; i++)
                    {
                        AibouSkinInfluence influence = mesh.SkinInfluences[checked((int)(range.Offset + i))];
                        skin = AddInfluence(skin, influence.BoneIndex, influence.Weight, bones);
                    }
                }

                position = Vector3.Transform(position, skin);
                normal = NormalizeOrZero(Vector3.TransformNormal(NormalizeOrZero(normal), skin));
                Vector3 tangent = new(vertex.Tangent.X, vertex.Tangent.Y, vertex.Tangent.Z);
                tangent = NormalizeOrZero(Vector3.TransformNormal(tangent, skin));
                vertex.Tangent = new Vector4(tangent, vertex.Tangent.W);
            }
            else
            {
                normal = NormalizeOrZero(normal);
            }

            vertex.Position = position;
            vertex.Normal = normal;
            destination[vertexIndex] = vertex;
        }
    }

    private static Matrix4x4 AddInfluence(Matrix4x4 skin, uint boneIndex, float weight, ReadOnlySpan<Matrix4x4> bones)
    {
        if (!float.IsFinite(weight) || weight < 0f)
        {
            throw new InvalidDataException("Skin influence weights must be finite and non-negative.");
        }
        if (weight == 0f)
        {
            return skin;
        }

        // The GPU vertex path clamps indices to the last available palette entry.
        int paletteIndex = (int)Math.Min(boneIndex, (uint)(bones.Length - 1));
        return AddScaled(skin, bones[paletteIndex], weight);
    }

    private static Matrix4x4 AddScaled(Matrix4x4 destination, Matrix4x4 source, float scale) => new(
        destination.M11 + source.M11 * scale, destination.M12 + source.M12 * scale,
        destination.M13 + source.M13 * scale, destination.M14 + source.M14 * scale,
        destination.M21 + source.M21 * scale, destination.M22 + source.M22 * scale,
        destination.M23 + source.M23 * scale, destination.M24 + source.M24 * scale,
        destination.M31 + source.M31 * scale, destination.M32 + source.M32 * scale,
        destination.M33 + source.M33 * scale, destination.M34 + source.M34 * scale,
        destination.M41 + source.M41 * scale, destination.M42 + source.M42 * scale,
        destination.M43 + source.M43 * scale, destination.M44 + source.M44 * scale);

    private static Vector3 NormalizeOrZero(Vector3 value)
    {
        float lengthSquared = value.LengthSquared();
        return lengthSquared > 1e-20f && float.IsFinite(lengthSquared)
            ? value / MathF.Sqrt(lengthSquared)
            : Vector3.Zero;
    }

    private static void ValidateMatrices(ReadOnlySpan<Matrix4x4> matrices)
    {
        foreach (Matrix4x4 matrix in matrices)
        {
            if (!IsFinite(matrix))
            {
                throw new InvalidDataException("Bone matrices must be finite.");
            }
        }
    }

    private static bool IsFinite(Matrix4x4 value) =>
        float.IsFinite(value.M11) && float.IsFinite(value.M12) && float.IsFinite(value.M13) && float.IsFinite(value.M14) &&
        float.IsFinite(value.M21) && float.IsFinite(value.M22) && float.IsFinite(value.M23) && float.IsFinite(value.M24) &&
        float.IsFinite(value.M31) && float.IsFinite(value.M32) && float.IsFinite(value.M33) && float.IsFinite(value.M34) &&
        float.IsFinite(value.M41) && float.IsFinite(value.M42) && float.IsFinite(value.M43) && float.IsFinite(value.M44);

    private static void EnsureFinite(Vector3 value, string message)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
        {
            throw new InvalidDataException(message);
        }
    }
}

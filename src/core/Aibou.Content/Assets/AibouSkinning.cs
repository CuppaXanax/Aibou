using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>CPU reference evaluator for four-inline and packed variable-count mesh skinning.</summary>
public static class AibouSkinning
{
    /// <summary>Evaluates a mesh vertex against current and previous skin matrices.</summary>
    /// <param name="mesh">Mesh containing the vertex and optional auxiliary influences.</param>
    /// <param name="vertexIndex">Vertex to evaluate.</param>
    /// <param name="currentMatrices">Current skeleton palette.</param>
    /// <param name="previousMatrices">Previous skeleton palette.</param>
    /// <param name="position">The undeformed position.</param>
    /// <returns>Current and previous skinned positions.</returns>
    public static (Vector3 Current, Vector3 Previous) EvaluatePosition(
        AibouMesh mesh,
        int vertexIndex,
        ReadOnlySpan<Matrix4x4> currentMatrices,
        ReadOnlySpan<Matrix4x4> previousMatrices,
        Vector3 position)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        mesh.ValidateSkinInfluences();
        if ((uint)vertexIndex >= (uint)mesh.Vertices.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(vertexIndex));
        }
        if (mesh.SkinInfluenceRanges.Length != 0 && mesh.SkinInfluenceRanges.Length != mesh.Vertices.Length)
        {
            throw new InvalidDataException("Skin influence ranges must be empty or match the vertex count.");
        }
        if (mesh.SkinInfluenceRanges.Length == 0 && mesh.SkinInfluences.Length != 0)
        {
            throw new InvalidDataException("Packed skin influences require per-vertex ranges.");
        }
        AibouSkinInfluenceRange selectedRange = default;
        if (mesh.SkinInfluenceRanges.Length != 0)
        {
            selectedRange = mesh.SkinInfluenceRanges[vertexIndex];
            if (selectedRange.Offset > (uint)mesh.SkinInfluences.Length ||
                selectedRange.Count > (uint)mesh.SkinInfluences.Length - selectedRange.Offset)
            {
                throw new InvalidDataException("Skin influence range exceeds the mesh influence array.");
            }
        }
        if (previousMatrices.Length < currentMatrices.Length)
        {
            throw new ArgumentException("Previous palette must contain at least as many entries as the current palette.", nameof(previousMatrices));
        }

        AibouVertex vertex = mesh.Vertices[vertexIndex];
        Matrix4x4 current = default;
        Matrix4x4 previous = default;
        Accumulate(ref current, ref previous, vertex.BoneIndex0, vertex.BoneWeights.X, currentMatrices, previousMatrices);
        Accumulate(ref current, ref previous, vertex.BoneIndex1, vertex.BoneWeights.Y, currentMatrices, previousMatrices);
        Accumulate(ref current, ref previous, vertex.BoneIndex2, vertex.BoneWeights.Z, currentMatrices, previousMatrices);
        Accumulate(ref current, ref previous, vertex.BoneIndex3, vertex.BoneWeights.W, currentMatrices, previousMatrices);
        if (mesh.SkinInfluenceRanges.Length != 0)
        {
            for (uint i = 0; i < selectedRange.Count; i++)
            {
                AibouSkinInfluence influence = mesh.SkinInfluences[selectedRange.Offset + i];
                Accumulate(ref current, ref previous, influence.BoneIndex, influence.Weight, currentMatrices, previousMatrices);
            }
        }

        Vector3 currentPosition = Vector3.Transform(position, current);
        Vector3 previousPosition = Vector3.Transform(position, previous);
        return (currentPosition, previousPosition);
    }

    private static void Accumulate(
        ref Matrix4x4 current,
        ref Matrix4x4 previous,
        uint boneIndex,
        float weight,
        ReadOnlySpan<Matrix4x4> currentMatrices,
        ReadOnlySpan<Matrix4x4> previousMatrices)
    {
        if (!float.IsFinite(weight) || weight < 0f)
        {
            throw new InvalidDataException("Skin influence weights must be finite and non-negative.");
        }
        if (weight == 0f)
        {
            return;
        }
        if (boneIndex >= (uint)currentMatrices.Length)
        {
            throw new InvalidDataException($"Skin influence bone index {boneIndex} exceeds the supplied palette.");
        }
        current = AddScaled(current, currentMatrices[(int)boneIndex], weight);
        previous = AddScaled(previous, previousMatrices[(int)boneIndex], weight);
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
}

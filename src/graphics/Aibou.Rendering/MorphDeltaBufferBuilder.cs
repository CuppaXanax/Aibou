using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Rendering;

/// <summary>
/// Builds interleaved position and normal morph deltas for a GPU structured buffer.
/// </summary>
public static class MorphDeltaBufferBuilder
{
    /// <summary>
    /// Packs all morph targets as two float4 values per target and vertex.
    /// </summary>
    /// <param name="mesh">The source mesh.</param>
    /// <returns>Position and normal deltas in target-major, vertex-major order.</returns>
    public static Vector4[] Pack(AibouMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        int vertexCount = mesh.Vertices.Length;
        int targetCount = mesh.MorphTargets.Length;
        var packed = new Vector4[System.Math.Max(1, checked(checked(targetCount * vertexCount) * 2))];
        for (int t = 0; t < targetCount; t++)
        {
            AibouMorphTarget target = mesh.MorphTargets[t];
            for (int v = 0; v < vertexCount; v++)
            {
                int index = (t * vertexCount + v) * 2;
                if (v < target.PositionDeltas.Length)
                {
                    packed[index] = new Vector4(target.PositionDeltas[v], 0);
                }

                if (v < target.NormalDeltas.Length)
                {
                    packed[index + 1] = new Vector4(target.NormalDeltas[v], 0);
                }
            }
        }
        return packed;
    }
}

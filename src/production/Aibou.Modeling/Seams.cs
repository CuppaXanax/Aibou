// Adapted from Anime Pilot models/seams.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Modeling;

/// <summary>Tailoring paths on indexed sheets and solids.</summary>
public static class Seams
{
    /// <summary>Traces the zero crossing of a marking field on a mesh. A closed path repeats its first point.</summary>
    public static Vector3[][] Trace(AibouMesh mesh, Field marking)
    {
        double[] values = new double[mesh.Vertices.Length];
        for (int i = 0; i < values.Length; i++)
        {
            Vector3 p = mesh.Vertices[i].Position;
            values[i] = marking(p.X, p.Y, p.Z);
        }
        Dictionary<Vector3, List<Vector3>> links = [];
        void Connect(Vector3 a, Vector3 b)
        {
            if (!links.TryGetValue(a, out List<Vector3>? neighbors))
            {
                neighbors = [];
                links.Add(a, neighbors);
            }
            if (!neighbors.Contains(b))
            {
                neighbors.Add(b);
            }
        }
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            Vector3? first = null;
            for (int j = 0; j < 3; j++)
            {
                uint a = mesh.Indices[i + j];
                uint b = mesh.Indices[i + (j + 1) % 3];
                if ((values[a] < 0) == (values[b] < 0))
                {
                    continue;
                }
                if (a > b)
                {
                    (a, b) = (b, a);
                }
                float t = (float)(values[a] / (values[a] - values[b]));
                Vector3 v = Vector3.Lerp(mesh.Vertices[a].Position, mesh.Vertices[b].Position, t);
                if (first is Vector3 u && u != v)
                {
                    Connect(u, v);
                    Connect(v, u);
                }
                first = v;
            }
        }
        List<Vector3[]> paths = [];
        foreach (Vector3 start in links.Keys.OrderBy(p => links[p].Count))
        {
            while (links[start].Count > 0)
            {
                List<Vector3> path = [start];
                Vector3 p = start;
                while (links[p].Count > 0)
                {
                    Vector3 next = links[p][^1];
                    links[p].RemoveAt(links[p].Count - 1);
                    links[next].Remove(p);
                    path.Add(next);
                    p = next;
                }
                paths.Add([.. path]);
            }
        }
        return [.. paths];
    }

    /// <summary>Runs round piping along each traced line before painting or skinning.</summary>
    public static AibouMesh Hem(AibouMesh mesh, Field marking, double radius, int sides = 6)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        return Forms.Join("Hem", [.. Trace(mesh, marking).Select(path =>
            Forms.Tube(path, path.Length - 1, sides, _ => radius))]);
    }
}

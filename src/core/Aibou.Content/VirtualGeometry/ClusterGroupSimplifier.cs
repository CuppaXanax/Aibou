using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Performs watertight Quadric Error Metric (QEM) half-edge collapse simplification on a cluster group while locking outer group boundaries to prevent cracks at LOD seams.
/// </summary>
internal static class ClusterGroupSimplifier
{
    private struct Quadric
    {
        public float A00, A01, A02, A03;
        public float A11, A12, A13;
        public float A22, A23;
        public float A33;

        public void AddPlane(Vector3 n, float d, float weight = 1f)
        {
            float a = n.X, b = n.Y, c = n.Z;
            A00 += a * a * weight;
            A01 += a * b * weight;
            A02 += a * c * weight;
            A03 += a * d * weight;
            A11 += b * b * weight;
            A12 += b * c * weight;
            A13 += b * d * weight;
            A22 += c * c * weight;
            A23 += c * d * weight;
            A33 += d * d * weight;
        }

        public void Add(in Quadric o)
        {
            A00 += o.A00;
            A01 += o.A01;
            A02 += o.A02;
            A03 += o.A03;
            A11 += o.A11;
            A12 += o.A12;
            A13 += o.A13;
            A22 += o.A22;
            A23 += o.A23;
            A33 += o.A33;
        }

        public readonly float Evaluate(Vector3 p)
        {
            float x = p.X, y = p.Y, z = p.Z;
            return A00 * x * x + 2f * A01 * x * y + 2f * A02 * x * z + 2f * A03 * x
                 + A11 * y * y + 2f * A12 * y * z + 2f * A13 * y
                 + A22 * z * z + 2f * A23 * z
                 + A33;
        }
    }

    public static (uint I0, uint I1, uint I2)[] Simplify(
        AibouVertex[] vertices,
        ReadOnlySpan<(uint I0, uint I1, uint I2)> groupTris,
        int targetTriCount,
        out float maxCollapseError,
        float maxEdgeLength = float.PositiveInfinity) =>
        Simplify(vertices, groupTris, targetTriCount, out maxCollapseError, maxEdgeLength, lockBoundaries: true);

    /// <summary>
    /// Simplifies a triangle group via Garland-Heckbert QEM edge collapses, optionally allowing open/UV boundary edges to collapse for aggressive far-LOD generation.
    /// </summary>
    public static (uint I0, uint I1, uint I2)[] Simplify(
        AibouVertex[] vertices,
        ReadOnlySpan<(uint I0, uint I1, uint I2)> groupTris,
        int targetTriCount,
        out float maxCollapseError,
        float maxEdgeLength,
        bool lockBoundaries)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentOutOfRangeException.ThrowIfNegative(targetTriCount);
        if (float.IsNaN(maxEdgeLength) || maxEdgeLength < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEdgeLength));
        }

        for (int i = 0; i < groupTris.Length; i++)
        {
            var tri = groupTris[i];
            if (tri.I0 >= (uint)vertices.Length || tri.I1 >= (uint)vertices.Length || tri.I2 >= (uint)vertices.Length)
            {
                throw new ArgumentException("Triangle index exceeds the vertex array.", nameof(groupTris));
            }
        }

        maxCollapseError = 0f;
        int triCount = groupTris.Length;
        if (triCount <= targetTriCount || triCount <= 2)
        {
            return groupTris.ToArray();
        }

        // 1. Remap group global vertex indices to compact local indices
        var globalToLocal = new Dictionary<uint, int>(triCount);
        var localToGlobal = new List<uint>(triCount);
        var positions = new List<Vector3>(triCount);

        var t0 = new int[triCount];
        var t1 = new int[triCount];
        var t2 = new int[triCount];
        var triAlive = new bool[triCount];

        int GetLocal(uint g)
        {
            if (globalToLocal.TryGetValue(g, out int l))
            {
                return l;
            }

            l = localToGlobal.Count;
            globalToLocal[g] = l;
            localToGlobal.Add(g);
            positions.Add(vertices[g].Position);
            return l;
        }

        for (int i = 0; i < triCount; i++)
        {
            t0[i] = GetLocal(groupTris[i].I0);
            t1[i] = GetLocal(groupTris[i].I1);
            t2[i] = GetLocal(groupTris[i].I2);
            triAlive[i] = t0[i] != t1[i] && t1[i] != t2[i] && t2[i] != t0[i];
        }

        int vCount = localToGlobal.Count;
        var vertTris = new List<int>[vCount];
        for (int i = 0; i < vCount; i++)
        {
            vertTris[i] = new List<int>(8);
        }

        // 2. Count undirected edges to detect group boundary edges
        var edgeCounts = new Dictionary<long, int>(triCount * 3);
        static long EdgeKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        void AddEdge(int a, int b)
        {
            long k = EdgeKey(a, b);
            edgeCounts[k] = edgeCounts.TryGetValue(k, out int c) ? c + 1 : 1;
        }

        for (int i = 0; i < triCount; i++)
        {
            if (!triAlive[i])
            {
                continue;
            }

            vertTris[t0[i]].Add(i);
            vertTris[t1[i]].Add(i);
            vertTris[t2[i]].Add(i);
            AddEdge(t0[i], t1[i]);
            AddEdge(t1[i], t2[i]);
            AddEdge(t2[i], t0[i]);
        }

        var isBoundary = new bool[vCount];
        if (lockBoundaries)
        {
            foreach (var kv in edgeCounts)
            {
                if (kv.Value == 1)
                {
                    int a = (int)(kv.Key >> 32);
                    int b = (int)(uint)kv.Key;
                    isBoundary[a] = true;
                    isBoundary[b] = true;
                }
            }
        }

        // 3. Accumulate normalized Garland-Heckbert plane quadrics
        var quadrics = new Quadric[vCount];
        var planeCounts = new int[vCount];
        for (int i = 0; i < triCount; i++)
        {
            if (!triAlive[i])
            {
                continue;
            }

            Vector3 p0 = positions[t0[i]];
            Vector3 p1 = positions[t1[i]];
            Vector3 p2 = positions[t2[i]];
            Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
            float len = cross.Length();
            if (len < 1e-8f)
            {
                continue;
            }

            Vector3 n = cross / len;
            float d = -Vector3.Dot(n, p0);
            quadrics[t0[i]].AddPlane(n, d);
            planeCounts[t0[i]]++;
            quadrics[t1[i]].AddPlane(n, d);
            planeCounts[t1[i]]++;
            quadrics[t2[i]].AddPlane(n, d);
            planeCounts[t2[i]]++;
        }

        var vertAlive = new bool[vCount];
        Array.Fill(vertAlive, true);
        var vertGen = new int[vCount];
        int aliveTris = 0;
        for (int i = 0; i < triAlive.Length; i++)
        {
            if (triAlive[i])
            {
                aliveTris++;
            }
        }

        // Strictly lock outer group boundary vertices (zero cracks or T-junctions across LOD seams)
        RunCollapsePass(
            targetTriCount,
            positions,
            t0, t1, t2,
            triAlive,
            vertTris,
            isBoundary,
            quadrics,
            planeCounts,
            vertAlive,
            vertGen,
            maxEdgeLength,
            ref aliveTris,
            ref maxCollapseError);

        var result = new List<(uint, uint, uint)>(aliveTris);
        for (int i = 0; i < triCount; i++)
        {
            if (!triAlive[i])
            {
                continue;
            }

            result.Add((localToGlobal[t0[i]], localToGlobal[t1[i]], localToGlobal[t2[i]]));
        }
        return result.ToArray();
    }

    private static void RunCollapsePass(
        int targetTriCount,
        List<Vector3> positions,
        int[] t0, int[] t1, int[] t2,
        bool[] triAlive,
        List<int>[] vertTris,
        bool[] isBoundary,
        Quadric[] quadrics,
        int[] planeCounts,
        bool[] vertAlive,
        int[] vertGen,
        float maxEdgeLength,
        ref int aliveTris,
        ref float maxCollapseError)
    {
        float maxEdgeLenSq = float.IsInfinity(maxEdgeLength) ? float.PositiveInfinity : maxEdgeLength * maxEdgeLength;
        var pq = new PriorityQueue<(int U, int V, int GenU, int GenV, float Err), float>(aliveTris * 3);

        void EnqueueHalfEdge(int u, int v)
        {
            if (u == v || !vertAlive[u] || !vertAlive[v])
            {
                return;
            }

            if (isBoundary[u])
            {
                return;
            }

            Quadric q = quadrics[u];
            q.Add(in quadrics[v]);
            int totalPlanes = System.Math.Max(1, planeCounts[u] + planeCounts[v]);
            float rmsSq = q.Evaluate(positions[v]) / totalPlanes;
            float edgeLen = Vector3.Distance(positions[u], positions[v]);
            if (edgeLen > maxEdgeLength)
            {
                return;
            }

            float err = MathF.Max(MathF.Sqrt(MathF.Max(0f, rmsSq)), edgeLen * 0.005f);
            pq.Enqueue((u, v, vertGen[u], vertGen[v], err), err);
        }

        for (int i = 0; i < triAlive.Length; i++)
        {
            if (!triAlive[i])
            {
                continue;
            }

            EnqueueHalfEdge(t0[i], t1[i]);
            EnqueueHalfEdge(t1[i], t0[i]);
            EnqueueHalfEdge(t1[i], t2[i]);
            EnqueueHalfEdge(t2[i], t1[i]);
            EnqueueHalfEdge(t2[i], t0[i]);
            EnqueueHalfEdge(t0[i], t2[i]);
        }

        while (aliveTris > targetTriCount && pq.TryDequeue(out var item, out _))
        {
            int u = item.U, v = item.V;
            if (!vertAlive[u] || !vertAlive[v] || vertGen[u] != item.GenU || vertGen[v] != item.GenV)
            {
                continue;
            }

            if (WouldFlipNormalsOrOverstretch(u, v, positions, t0, t1, t2, triAlive, vertTris[u], maxEdgeLenSq))
            {
                continue;
            }

            // Execute half-edge collapse u -> v
            vertAlive[u] = false;
            quadrics[v].Add(in quadrics[u]);
            planeCounts[v] += planeCounts[u];
            vertGen[v]++;
            if (item.Err > maxCollapseError)
            {
                maxCollapseError = item.Err;
            }

            var uTris = vertTris[u];
            var vTris = vertTris[v];
            for (int k = 0; k < uTris.Count; k++)
            {
                int ti = uTris[k];
                if (!triAlive[ti])
                {
                    continue;
                }

                if (t0[ti] == u)
                {
                    t0[ti] = v;
                }

                if (t1[ti] == u)
                {
                    t1[ti] = v;
                }

                if (t2[ti] == u)
                {
                    t2[ti] = v;
                }

                if (t0[ti] == t1[ti] || t1[ti] == t2[ti] || t2[ti] == t0[ti])
                {
                    triAlive[ti] = false;
                    aliveTris--;
                }
                else
                {
                    vTris.Add(ti);
                }
            }

            // Re-enqueue updated half-edges around v
            for (int k = 0; k < vTris.Count; k++)
            {
                int ti = vTris[k];
                if (!triAlive[ti])
                {
                    continue;
                }

                int a = t0[ti], b = t1[ti], c = t2[ti];
                if (a == v)
                {
                    EnqueueHalfEdge(v, b);
                    EnqueueHalfEdge(b, v);
                    EnqueueHalfEdge(v, c);
                    EnqueueHalfEdge(c, v);
                }
                else if (b == v)
                {
                    EnqueueHalfEdge(v, a);
                    EnqueueHalfEdge(a, v);
                    EnqueueHalfEdge(v, c);
                    EnqueueHalfEdge(c, v);
                }
                else if (c == v)
                {
                    EnqueueHalfEdge(v, a);
                    EnqueueHalfEdge(a, v);
                    EnqueueHalfEdge(v, b);
                    EnqueueHalfEdge(b, v);
                }
            }
        }
    }

    private static bool WouldFlipNormalsOrOverstretch(
        int u, int v,
        List<Vector3> positions,
        int[] t0, int[] t1, int[] t2,
        bool[] triAlive,
        List<int> uTris,
        float maxEdgeLenSq)
    {
        Vector3 pv = positions[v];
        for (int k = 0; k < uTris.Count; k++)
        {
            int ti = uTris[k];
            if (!triAlive[ti])
            {
                continue;
            }

            int a = t0[ti], b = t1[ti], c = t2[ti];
            if (a == v || b == v || c == v)
            {
                continue;
            }

            Vector3 pa = positions[a], pb = positions[b], pc = positions[c];
            Vector3 oldN = Vector3.Cross(pb - pa, pc - pa);

            Vector3 na = a == u ? pv : pa;
            Vector3 nb = b == u ? pv : pb;
            Vector3 nc = c == u ? pv : pc;
            if (!float.IsInfinity(maxEdgeLenSq) &&
                (Vector3.DistanceSquared(na, nb) > maxEdgeLenSq ||
                 Vector3.DistanceSquared(nb, nc) > maxEdgeLenSq ||
                 Vector3.DistanceSquared(nc, na) > maxEdgeLenSq))
            {
                return true;
            }

            Vector3 newN = Vector3.Cross(nb - na, nc - na);

            float oldLenSq = oldN.LengthSquared();
            float newLenSq = newN.LengthSquared();
            if (newLenSq < 1e-14f)
            {
                return true;
            }

            if (oldLenSq > 1e-14f && Vector3.Dot(oldN, newN) <= 0.1f * MathF.Sqrt(oldLenSq * newLenSq))
            {
                return true;
            }
        }
        return false;
    }
}

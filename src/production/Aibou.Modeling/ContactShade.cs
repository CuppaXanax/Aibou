// Adapted from Anime Pilot models/shade.ts: sample the outward hemisphere and bake openness.
using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Modeling;

/// <summary>Bakes local occlusion into authored geometry.</summary>
public static class ContactShade
{
    /// <summary>Samples a distance field of nearby blockers. Modifies the openness channel (UV1.y) in place.</summary>
    public static void Bake(AibouMesh receiver, Field blockers, float reach = .06f, float strength = .4f, int samples = 12)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reach);
        foreach (ref AibouVertex vertex in receiver.Vertices.AsSpan())
        {
            Vector3 n = vertex.Normal;
            Vector3 u = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.Y) > .9f ? Vector3.UnitX : Vector3.UnitY));
            Vector3 v = Vector3.Cross(n, u);
            float blocked = 0;
            for (int i = 0; i < samples; i++)
            {
                float z = (i + .5f) / samples;
                float a = 2.399963f * i;
                Vector3 ray = z * n + MathF.Sqrt(1 - z * z) * (u * MathF.Cos(a) + v * MathF.Sin(a));
                float t = reach * .02f;
                for (int step = 0; step < 16 && t < reach; step++)
                {
                    Vector3 p = vertex.Position + ray * t;
                    float d = (float)blockers(p.X, p.Y, p.Z);
                    if (d < reach * .01f)
                    {
                        blocked += 1 - t / reach;
                        break;
                    }
                    t += d;
                }
            }
            vertex.TexCoord1.Y = Math.Clamp(vertex.TexCoord1.Y - blocked * strength / samples, 0, 1);
        }
    }
}

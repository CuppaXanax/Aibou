// View and lighting conventions adapted from Anime Pilot tests/studio.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Shaders;

namespace Aibou.Modeling.Studio;

/// <summary>Deterministic CPU proof renderer for opaque procedural meshes and CPU-callable surface functions.</summary>
public sealed class PhotoStudio
{
    /// <summary>Width and height of the square image in pixels.</summary>
    public int Size { get; init; } = 800;
    /// <summary>Linear supersampling factor before box filtering.</summary>
    public int SamplesPerAxis { get; init; } = 2;
    /// <summary>Unit direction toward the main light.</summary>
    public Vector3 Key { get; init; } = Vector3.Normalize(new(.34f, .86f, .46f));
    /// <summary>Background colour in sRGB byte units.</summary>
    public Vector3 Background { get; init; } = new(198, 201, 208);
    /// <summary>Maximum silhouette width at output resolution.</summary>
    public float OutlinePixels { get; init; } = 2;

    private readonly record struct Hit(int Mesh, int Offset, float B, float C);

    /// <summary>Deform positions per view without changing cached rest meshes. The shader returns linear RGB.</summary>
    public Photo Shoot(StudioView view, IReadOnlyList<AibouMesh> parts,
        Func<SurfaceValues, LightValues, Float3> shade, Func<AibouVertex, Vector3>? deform = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Size);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(SamplesPerAxis);
        int width = checked(Size * SamplesPerAxis);
        int count = checked(width * width);
        Hit[] hits = new Hit[count];
        float[] depth = new float[count];
        Vector3 eye = view.Direction;
        Vector3 right = Vector3.Cross(Vector3.UnitY, eye);
        Vector3 center = right * view.CenterX + Vector3.UnitY * view.CenterY;
        float distance = view.Height * .5f / MathF.Tan(view.Fov * MathF.PI / 360);
        float focal = distance * width / view.Height;
        Vector3[][] positions = new Vector3[parts.Count][];
        for (int part = 0; part < parts.Count; part++)
        {
            AibouMesh mesh = parts[part];
            Vector3[] screen = new Vector3[mesh.Vertices.Length];
            Vector3[] world = new Vector3[screen.Length];
            positions[part] = world;
            for (int i = 0; i < screen.Length; i++)
            {
                AibouVertex vertex = mesh.Vertices[i];
                world[i] = deform?.Invoke(vertex) ?? vertex.Position;
                Vector3 p = world[i] - center;
                float reciprocal = 1 / (distance - Vector3.Dot(p, eye));
                screen[i] = new(width * .5f + focal * reciprocal * Vector3.Dot(p, right),
                    width * .5f - focal * reciprocal * p.Y, reciprocal);
            }
            for (int k = 0; k < mesh.Indices.Length; k += 3)
            {
                Raster(screen[mesh.Indices[k]], screen[mesh.Indices[k + 1]], screen[mesh.Indices[k + 2]],
                    part, k, width, depth, hits);
            }
        }
        Vector3[] colors = new Vector3[count];
        float[] ink = new float[count];
        LightValues light = new()
        {
            LightDirection = ToFloat(Key), LightColor = new(1), Shadow = 1, AmbientIrradiance = new(1)
        };
        for (int i = 0; i < count; i++)
        {
            if (depth[i] == 0)
            {
                colors[i] = Background;
                continue;
            }
            Hit h = hits[i];
            AibouMesh part = parts[h.Mesh];
            uint ia = part.Indices[h.Offset];
            uint ib = part.Indices[h.Offset + 1];
            uint ic = part.Indices[h.Offset + 2];
            ref AibouVertex a = ref part.Vertices[ia];
            ref AibouVertex b = ref part.Vertices[ib];
            ref AibouVertex c = ref part.Vertices[ic];
            float wa = 1 - h.B - h.C;
            Vector3[] points = positions[h.Mesh];
            Vector3 p = points[ia] * wa + points[ib] * h.B + points[ic] * h.C;
            Vector3 rest = a.Position * wa + b.Position * h.B + c.Position * h.C;
            Vector3 normal = Forms.Unit(a.Normal * wa + b.Normal * h.B + c.Normal * h.C, eye);
            Vector2 uv = a.TexCoord * wa + b.TexCoord * h.B + c.TexCoord * h.C;
            Vector2 uv1 = a.TexCoord1 * wa + b.TexCoord1 * h.B + c.TexCoord1 * h.C;
            Vector4 color = a.Color * wa + b.Color * h.B + c.Color * h.C;
            ink[i] = color.W;
            light.ViewDirection = ToFloat(Vector3.Normalize(center + eye * distance - p));
            SurfaceValues surface = new()
            {
                TexCoord = new(uv.X, uv.Y), TexCoord1 = new(uv1.X, uv1.Y),
                VertexColor = new(color.X, color.Y, color.Z, color.W),
                BaseColor = new(color.X, color.Y, color.Z),
                WorldPosition = ToFloat(p), ObjectPosition = ToFloat(p), RestPosition = ToFloat(rest),
                Normal = ToFloat(normal), RestNormal = ToFloat(normal)
            };
            Float3 rgb = shade(surface, light);
            colors[i] = new(Srgb(rgb.x), Srgb(rgb.y), Srgb(rgb.z));
        }
        return Resolve(width, depth, colors, ink, hits, view.Height);
    }

    private static Float3 ToFloat(Vector3 v) => new(v.X, v.Y, v.Z);
    private static float Srgb(float x) => 255 * Math.Clamp(x < .0031308f ? x * 12.92f : 1.055f * MathF.Pow(x, 1 / 2.4f) - .055f, 0, 1);

    private static void Raster(Vector3 a, Vector3 b, Vector3 c, int mesh, int offset, int width, float[] depth, Hit[] hits)
    {
        Vector3 u = b - a;
        Vector3 v = c - a;
        float det = u.X * v.Y - u.Y * v.X;
        if (Math.Abs(det) < 1e-7f || Math.Min(a.Z, Math.Min(b.Z, c.Z)) <= 0)
        {
            return;
        }
        Vector3 lo = Vector3.Max(Vector3.Zero, Vector3.Min(a, Vector3.Min(b, c)));
        Vector3 hi = Vector3.Min(new Vector3(width - 1), Vector3.Max(a, Vector3.Max(b, c)));
        for (int j = (int)lo.Y; j <= hi.Y; j++)
        {
            for (int i = (int)lo.X; i <= hi.X; i++)
            {
                float x = i + .5f - a.X;
                float y = j + .5f - a.Y;
                float wb = (x * v.Y - y * v.X) / det;
                float wc = (u.X * y - u.Y * x) / det;
                int p = j * width + i;
                float z = a.Z + wb * u.Z + wc * v.Z;
                if (wb >= 0 && wc >= 0 && wb + wc <= 1 && z > depth[p])
                {
                    depth[p] = z;
                    hits[p] = new(mesh, offset, wb * b.Z / z, wc * c.Z / z);
                }
            }
        }
    }

    private Photo Resolve(int width, float[] depth, Vector3[] colors, float[] ink, Hit[] hits, float height)
    {
        int samples = SamplesPerAxis;
        byte[] output = new byte[Size * Size * 4];
        int radius = (int)Math.Ceiling(OutlinePixels * samples);
        // Expand only visible discontinuities rather than searching a disk around every supersample.
        int[] outline = new int[depth.Length];
        for (int y = 1; y < width - 1; y++)
        {
            for (int x = 1; x < width - 1; x++)
            {
                int p = y * width + x;
                if (depth[p] == 0 || ink[p] <= 0)
                {
                    continue;
                }
                float back = Math.Min(Math.Min(depth[p - width], depth[p + width]), Math.Min(depth[p - 1], depth[p + 1]));
                if (1 / back - 1 / depth[p] <= height * .012f)
                {
                    continue;
                }
                float reach = ink[p] * OutlinePixels * samples;
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if ((uint)(x + dx) >= width || (uint)(y + dy) >= width || dx * dx + dy * dy > reach * reach)
                        {
                            continue;
                        }
                        int q = p + dy * width + dx;
                        float threshold = hits[p].Mesh == hits[q].Mesh ? .085f : .027f;
                        if (1 / depth[q] - 1 / depth[p] > height * threshold &&
                            (outline[q] == 0 || depth[outline[q]] < depth[p]))
                        {
                            outline[q] = p;
                        }
                    }
                }
            }
        }
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                Vector3 sum = default;
                for (int sy = y * samples; sy < (y + 1) * samples; sy++)
                {
                    for (int sx = x * samples; sx < (x + 1) * samples; sx++)
                    {
                        int p = sy * width + sx;
                        int front = outline[p];
                        sum += front != 0 ? colors[front] * .19f + new Vector3(10, 6, 10) : colors[p];
                    }
                }
                Vector3 rgb = sum / (samples * samples);
                int dst = (y * Size + x) * 4;
                output[dst] = (byte)rgb.X;
                output[dst + 1] = (byte)rgb.Y;
                output[dst + 2] = (byte)rgb.Z;
                output[dst + 3] = 255;
            }
        }
        return new(Size, output);
    }
}

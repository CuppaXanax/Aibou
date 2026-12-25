using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Content.Importers;

namespace HeadLab;

sealed class Study
{
    public readonly AibouTexture Atlas;
    public readonly float Roughness;
    public readonly List<Vector4> Original = [], Rebuilt = [];
    public readonly Dictionary<Vector3, Vector3> ArmWeights = [];
    public readonly uint HeadOriginal, HeadRebuilt;

    public Study(string path)
    {
        using var file = File.OpenRead(path);
        var package = new GltfAssetImporter().ImportModelAsync(path, file).GetAwaiter().GetResult();
        Atlas = package.Textures.Single();
        Roughness = package.Materials.Single().GetScalar(MaterialParameterNames.Roughness);
        var parts = Profiles.Parts(package.Meshes.Single(), package.Skeleton).OrderBy(p => p.Length == 7440 || p.Length == 544)
            .ThenByDescending(p => p.Length).ToArray();
        if (!parts.Select(p => p.Length).SequenceEqual([1608, 952, 952, 752, 576, 576, 7440, 544]))
        {
            throw new InvalidDataException("Expected the eight visible parts of anderlenolan's Gromit GLB.");
        }
        float height = parts[0].Max(t => t.A.P.Y) - parts[0].Min(t => t.A.P.Y);
        Console.WriteLine("Sampled vertex + centroid distances as % of bare head height (median / p95 / max)");
        foreach (var source in parts)
        {
            var (label, kind, rows, cols) = source.Length switch
            {
                1608 => ("head", 0, 32, 64),
                952 => ("ear", 1, 32, 28),
                752 => ("nose", 2, 18, 24),
                576 => ("eye", 3, 0, 48),
                7440 => ("body", 4, 0, 0),
                _ => ("tail", 5, 0, 0)
            };
            Triangle[] fit = kind switch
            {
                3 => Profiles.Eye(source, cols),
                4 => BranchSurface.Rebuild(source, .006f),
                5 => BranchSurface.Rebuild(source, .003f),
                _ => Profiles.Loft(source, rows, cols)
            };
            string forward = Measure(source, fit, height);
            string reverse = Measure(fit, source, height);
            Console.WriteLine($"{label,-5} {source.Length,4} -> {fit.Length,5} tris | source to fit {forward} | fit to source {reverse}");
            Pack(Original, source, kind, height, false);
            Pack(Rebuilt, fit, kind, height, true);
            if (kind < 4)
            {
                HeadOriginal = (uint)Original.Count / 3;
                HeadRebuilt = (uint)Rebuilt.Count / 3;
            }
        }
    }

    static string Measure(Triangle[] samples, Triangle[] target, float height)
    {
        var surface = new Surface(target);
        var positions = samples.SelectMany(t => new[] { t.A.P, t.B.P, t.C.P, (t.A.P + t.B.P + t.C.P) / 3 });
        float[] errors = positions.Distinct().Select(p => surface.Nearest(p).Error * 100 / height).Order().ToArray();
        if (!float.IsFinite(errors[0]) || !float.IsFinite(errors[^1]))
        {
            throw new InvalidDataException("Non-finite reconstructed surface distance.");
        }
        return $"{errors[errors.Length / 2]:F3} / {errors[(int)(.95 * errors.Length)]:F3} / {errors[^1]:F3}";
    }

    void Pack(List<Vector4> data, Triangle[] tris, int kind, float height, bool transferred)
    {
        foreach (ref readonly var t in tris.AsSpan())
        {
            // A new triangle may straddle two UV islands. Interpolate sampled colours there,
            // rather than interpolating UVs through unrelated parts of the atlas.
            bool seam = transferred && (Split(t.A, t.B) || Split(t.B, t.C) || Split(t.C, t.A));
            Emit(t.A, seam);
            Emit(t.B, seam);
            Emit(t.C, seam);
        }

        static bool Split(Vertex a, Vertex b) =>
            Vector2.Distance(a.UV, b.UV) > .003f + 1.8f * Vector3.Distance(a.P, b.P);

        void Emit(Vertex v, bool seam)
        {
            if (transferred && kind == 4)
            {
                ArmWeights[v.P] = v.ArmWeight;
            }
            data.Add(new Vector4(v.P, kind));
            data.Add(new Vector4(v.N, v.Error / height));
            if (seam)
            {
                int x = Math.Clamp((int)(v.UV.X * Atlas.Width), 0, (int)Atlas.Width - 1);
                int y = Math.Clamp((int)(v.UV.Y * Atlas.Height), 0, (int)Atlas.Height - 1);
                int i = (y * (int)Atlas.Width + x) * 4;
                var rgba = Atlas.RgbaPixels;
                data.Add(new Vector4(rgba[i] / 255f, rgba[i + 1] / 255f, rgba[i + 2] / 255f, 1));
            }
            else
            {
                data.Add(new Vector4(v.UV, 0, 0));
            }
        }
    }
}

using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Cinematics.Movie;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;

namespace HeadLab;

internal static class Portrait
{
    private static readonly PathMaterial[] Palette =
    [
        new(1, new(.69f, .55f, .405f), Roughness: .83f),
        new(2, new(.104f, .047f, .029f), Roughness: .74f),
        new(3, new(.012f, .006f, .005f), Roughness: .135f),
        new(4, new(.93f, .89f, .79f), Roughness: .36f),
        new(5, new(.009f, .008f, .011f), Roughness: .21f),
        new(6, new(.37f, .205f, .113f)),
        new(7, new(.105f, .036f, .015f)),
        new(8, new(.27f, .055f, .035f)),
        new(9, new(.075f, .145f, .16f)),
        new(10, new(.63f, .4f, .18f))
    ];

    internal static void Render(Study study, string path, bool draft, bool convergence)
    {
        int width = draft ? 360 : 1080;
        int height = width;
        var triangles = new List<RayTriangle>();
        var mesh = study.Rebuilt;
        if (!study.ArmWeights.Values.Any(w => w.Z > .99f))
        {
            throw new InvalidDataException("Portrait requires the source arm joints and skin weights.");
        }
        for (int i = 0; i < mesh.Count; i += 9)
        {
            int kind = (int)mesh[i].W;
            uint material = kind switch
            {
                1 => 2,
                2 => 3,
                3 => (mesh[i].Z + mesh[i + 3].Z + mesh[i + 6].Z) / 3 > .224f ? 5u : 4u,
                _ => 1
            };
            RayVertex Corner(int index)
            {
                Vector4 p = mesh[index], n = mesh[index + 1];
                Vector3 position = new(p.X, p.Y, p.Z);
                Vector3 normal = Vector3.Normalize(new(n.X, n.Y, n.Z));
                if (kind == 0 && p.Z > .12f)
                {
                    // Push a soft arch over each eye and transform its shading normal with the slope.
                    float x = (MathF.Abs(p.X) - .029f) / .046f;
                    float y = (p.Y - 1.228f + .13f * p.X) / .024f;
                    float arch = .014f * MathF.Exp(-x * x - y * y);
                    position.Z += arch;
                    normal = Vector3.Normalize(normal + 2 * arch * normal.Z *
                        new Vector3(MathF.CopySign(1, p.X) * x / .046f + .13f * y / .024f, y / .024f, 0));
                }
                if (kind == 1)
                {
                    float side = MathF.CopySign(1, position.X);
                    Rotate(ref position, ref normal, new(side * .048f, 1.254f, .066f),
                        Quaternion.CreateFromYawPitchRoll(-side * .38f, 0, -side * .035f), 1);
                }
                if (kind == 3)
                {
                    var center = new Vector3(MathF.CopySign(.03005f, mesh[i].X + mesh[i + 3].X + mesh[i + 6].X), 1.1904f, .1996f);
                    normal = Vector3.Normalize(position - center);
                    var gaze = Quaternion.CreateFromYawPitchRoll(-.074f - MathF.CopySign(.054f, center.X), .028f, 0);
                    position = center + Vector3.Transform(position - center, gaze) - .007f * Vector3.UnitZ;
                    normal = Vector3.Transform(normal, gaze);
                }
                if (kind == 4)
                {
                    PoseArm(ref position, ref normal, study.ArmWeights[position]);
                }
                if (kind < 4)
                {
                    var neck = new Vector3(0, .96f, .07f);
                    var tilt = Quaternion.CreateFromYawPitchRoll(-.19f, .035f, .135f);
                    position = neck + Vector3.Transform(position - neck, tilt);
                    normal = Vector3.Transform(normal, tilt);
                }
                return Vertex(position, normal);
            }
            triangles.Add(new RayTriangle(1, (uint)(i / 9), Corner(i), Corner(i + 3), Corner(i + 6),
                new RaySurface(material, TwoSided: true)));
        }

        // Shallow miniature set: wallpaper, picture mouldings and the edge of a velvet curtain.
        void Panel(float x, float y, float z, float w, float h, uint material)
        {
            RayVertex At(float u, float v) => Vertex(new(x + u * w, y + v * h, z), Vector3.UnitZ);
            var surface = new RaySurface(material, TwoSided: true);
            triangles.Add(new(2, (uint)triangles.Count, At(0, 0), At(1, 0), At(1, 1), surface));
            triangles.Add(new(2, (uint)triangles.Count, At(0, 0), At(1, 1), At(0, 1), surface));
        }
        Panel(-2, 0, -.85f, 4, 3, 6);
        for (int i = -12; i <= 12; i++)
        {
            Panel(i * .084f, .4f, -.84f, .006f, 1.5f, 10);
            for (int j = 0; j < 10; j++)
            {
                Panel(i * .084f + .038f, .59f + .127f * j, -.83f, .012f, .027f, 8);
            }
        }
        Panel(-1, .18f, -.73f, 2, .65f, 7);
        Panel(-1, .82f, -.71f, 2, .022f, 10);
        Panel(-1, .84f, -.7f, 2, .04f, 7);
        Panel(-.72f, 1.035f, -.7f, .39f, .36f, 7);
        Panel(-.69f, 1.065f, -.69f, .33f, .3f, 10);
        Panel(-.68f, 1.075f, -.68f, .31f, .28f, 9);
        Panel(-.68f, 1.075f, -.67f, .31f, .115f, 6);
        Panel(.39f, .35f, -.58f, .65f, 1.55f, 8);
        for (int i = 0; i < 5; i++)
        {
            Panel(.42f + i * .08f, .35f, -.56f, .018f, 1.55f, 7);
        }

        var target = new Vector3(-.019f, 1.031f, .12f);
        AreaLight Softbox(Vector3 position, float w, float h, float nits, Vector3 color)
        {
            Vector3 axis = Vector3.Normalize(target - position);
            Quaternion rotation = Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitZ, axis), 1 + axis.Z));
            return AreaLight.CreateRectangle(position, rotation, w, h, 8, nits, color, 1);
        }
        var scene = PathSceneFactory.Create(triangles.ToArray(), Palette, [
            Softbox(new(-.56f, 2.07f, .98f), .56f, .43f, 56, new(1, .84f, .69f)),
            Softbox(new(.43f, 1.78f, -.18f), .54f, .32f, 27, new(1, .62f, .34f)),
            Softbox(new(.69f, 1.54f, 1.36f), .27f, .24f, 48, new(.82f, .9f, 1))
        ], new(.38f, .345f, .34f));
        var camera = CameraState.CreateDefault((uint)width, (uint)height);
        camera.Position = new(-.42f, 1.12f, 3.36f);
        camera.Target = target;
        camera.FovYRadians = .246f;
        camera.NearPlane = .05f;
        camera.FarPlane = 8;
        using var tracer = new PathTracer(scene, new PathCamera(camera, .024f, 3.21f), width, height, 3);
        var pixels = new PathLayers[width * height];
        if (convergence)
        {
            int[] levels = [32, 128, 512];
            var queue = new MovieWorkQueue(path + ".samples", $"portrait-v1-{tracer.Fingerprint:X16}",
                width, height, levels.Length, width);
            int previous = 0;
            foreach (var item in queue.Items)
            {
                int samples = levels[item.Index];
                var timer = Stopwatch.StartNew();
                bool cached = queue.IsComplete(item);
                if (cached)
                {
                    queue.Read(item).AsSpan().CopyTo(MemoryMarshal.AsBytes(pixels.AsSpan()));
                }
                else
                {
                    Parallel.For(0, height, y => tracer.AccumulateTile(0, y, width, 1, previous, samples,
                        11, 1, 5, pixels.AsSpan(y * width, width)));
                    queue.Publish(item, MemoryMarshal.AsBytes(pixels.AsSpan()));
                }
                Console.WriteLine($"{samples} spp: {timer.Elapsed.TotalSeconds:F2}s {(cached ? "read" : "incremental")}, {tracer.Fingerprint:X16}");
                previous = samples;
            }
            // Subtract the shared prefix so neither candidate contains samples from its target.
            var prefix = ReadLayers(queue, 1);
            var heldOut = new Vector3[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                heldOut[i] = (pixels[i].Beauty * 512 - prefix[i].Beauty * 128) / 384;
            }
            Compare(path, 32, ReadLayers(queue, 0), heldOut, width, height);
            Compare(path, 128, prefix, heldOut, width, height);
            Compare(path, 512, pixels, null, width, height);
            return;
        }
        Parallel.For(0, height, y => tracer.RenderTile(0, y, width, 1, draft ? 8 : 32, 11, 1, 5, pixels.AsSpan(y * width, width)));
        WriteExr(path, Array.ConvertAll(pixels, p => p.Beauty), width, height);
        WritePng(path, PathFilmDenoiser.DenoiseLayers(pixels, width, height), width, height);
    }

    private static PathLayers[] ReadLayers(MovieWorkQueue queue, int index) =>
        MemoryMarshal.Cast<byte, PathLayers>(queue.Read(queue.Items[index])).ToArray();

    private static void Compare(string path, int samples, PathLayers[] pixels, Vector3[]? reference, int width, int height)
    {
        string image = Path.ChangeExtension(path, $"{samples}.png");
        var rgb = Array.ConvertAll(pixels, p => p.Beauty);
        WriteExr(image, rgb, width, height);
        WritePng(Path.ChangeExtension(image, "raw.png"), rgb, width, height);
        var timer = Stopwatch.StartNew();
        var baseline = LegacyFilter(pixels, width, height);
        double legacyMs = timer.Elapsed.TotalMilliseconds;
        timer.Restart();
        var guided = PathFilmDenoiser.DenoiseLayers(pixels, width, height);
        double guidedMs = timer.Elapsed.TotalMilliseconds;
        WritePng(Path.ChangeExtension(image, "legacy.png"), baseline, width, height);
        WritePng(image, guided, width, height);
        Console.WriteLine($"{samples} spp: legacy {legacyMs:F1} ms, guided {guidedMs:F1} ms");
        if (reference is not null)
        {
            void Report(string name, double left, double top, double right, double bottom)
            {
                double Rmse(Vector3[] values)
                {
                    double error = 0;
                    int count = 0;
                    for (int y = (int)(top * height); y < (int)(bottom * height); y++)
                    {
                        for (int x = (int)(left * width); x < (int)(right * width); x++)
                        {
                            int i = y * width + x;
                            error += Vector3.DistanceSquared(values[i], reference[i]);
                            count += 3;
                        }
                    }
                    return Math.Sqrt(error / count);
                }
                Console.WriteLine($"{name} linear RMSE raw/legacy/guided: {Rmse(rgb):F6}/{Rmse(baseline):F6}/{Rmse(guided):F6}");
            }
            Report("frame", 0, 0, 1, 1);
            Report("face", .35, .27, .61, .62);
            Report("chest", .4, .76, .6, .94);
            Report("wall", .1, .36, .29, .57);
            Report("eyes", .36, .22, .56, .38);
        }
    }

    private static void WriteExr(string path, Vector3[] rgb, int width, int height)
    {
        using var exr = File.Create(Path.ChangeExtension(path, ".exr"));
        LinearImageExport.WriteExrHalf(exr, rgb, width, height);
    }

    private static Vector3[] LegacyFilter(PathLayers[] pixels, int width, int height)
    {
        Vector3[] result = new Vector3[pixels.Length];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                var center = pixels[i];
                Vector3 sum = default;
                float weights = 0;
                for (int v = Math.Max(0, y - 3); v <= Math.Min(height - 1, y + 3); v++)
                {
                    for (int u = Math.Max(0, x - 3); u <= Math.Min(width - 1, x + 3); u++)
                    {
                        var p = pixels[v * width + u];
                        float distance = (u - x) * (u - x) + (v - y) * (v - y);
                        float w = MathF.Exp(-.12f * distance - 24 * Vector3.DistanceSquared(p.Albedo, center.Albedo)
                            - 9 * Vector3.DistanceSquared(p.Normal, center.Normal));
                        sum += p.Beauty * w;
                        weights += w;
                    }
                }
                result[i] = sum / weights;
            }
        });
        return result;
    }

    private static void WritePng(string path, Vector3[] rgb, int width, int height)
    {
        float[] rgba = new float[width * height * 4];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * width + x;
                float dx = (float)x / width - .5f, dy = (float)y / height - .5f;
                Vector3 c = rgb[i] * (1 - .95f * (dx * dx + dy * dy));
                rgba[4 * i] = c.X;
                rgba[4 * i + 1] = c.Y;
                rgba[4 * i + 2] = c.Z;
                rgba[4 * i + 3] = 1;
            }
        });
        new PhysicalImagingSettings { FNumber = 1.4, ExposureTimeSeconds = 1d / 48, Iso = 3200 }
            .MoviePngDisplayTransform(rgba, width, height);
        using var png = File.Create(path);
        MovieImageWriter.WritePng(png, rgba, width, height);
    }

    private static void PoseArm(ref Vector3 position, ref Vector3 normal, Vector3 weight)
    {
        if (weight.X <= 0)
        {
            return;
        }
        float side = MathF.CopySign(1, position.X);
        // Bind-space pivots, applied from the hand back up the chain.
        float knuckle = .62f - .35f * (position.Z - .09f);
        float curl = Math.Clamp((MathF.Abs(position.X) - knuckle + .028f) / .075f, 0, 1);
        Rotate(ref position, ref normal, new(side * knuckle, .702f, position.Z),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -side * 1.85f), curl * weight.Z);
        Rotate(ref position, ref normal, new(side * .501f, .731f, .093f),
            Quaternion.CreateFromYawPitchRoll(side * 1.15f, .55f, -side * .18f), weight.Z);
        Rotate(ref position, ref normal, new(side * .316f, .814f, .003f),
            Quaternion.CreateFromYawPitchRoll(-side * .15f, -.30f, -side * 1.035f), weight.Y);
        Rotate(ref position, ref normal, new(side * .136f, .895f, .004f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -side * (.30f - side * .055f)), weight.X);
    }

    private static void Rotate(ref Vector3 position, ref Vector3 normal, Vector3 pivot, Quaternion rotation, float weight)
    {
        var q = Quaternion.Slerp(Quaternion.Identity, rotation, Math.Clamp(weight, 0, 1));
        position = pivot + Vector3.Transform(position - pivot, q);
        normal = Vector3.Transform(normal, q);
    }

    private static RayVertex Vertex(Vector3 p, Vector3 n) => new(p, n, Vector4.UnitX, Vector2.Zero, Vector4.One);
}

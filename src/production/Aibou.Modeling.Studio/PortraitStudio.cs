using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Modeling.Anime;
using Aibou.Rendering.Anime;
using Aibou.Shaders;

namespace Aibou.Modeling.Studio;

/// <summary>Command-line portrait workflow. Each framing pair is centre Y and vertical span, in metres.</summary>
public sealed record PortraitStudio(string Name, Vector2 Face, Vector2 Bust, Vector2 Turn, Vector2 Full, DrawingSheet Sheet)
{
    private IEnumerable<StudioView> Views(string selection)
    {
        var faces = StudioView.Orbit("face", [0, 30, 45, 60, 75, 90, -45], Face.X, Face.Y);
        var busts = StudioView.Orbit("bust", [0, 90, 180, 30, 45], Bust.X, Bust.Y);
        var turns = StudioView.Orbit("turn", Enumerable.Range(0, 31).Select(i => i * 5), Turn.X, Turn.Y);
        StudioView[] full = [new("front", 0, Full.X, Full.Y), new("side", 90, Full.X, Full.Y),
            new("back", 180, Full.X, Full.Y), new("right", -90, Full.X, Full.Y)];
        return selection switch
        {
            "face" => faces, "bust" => busts, "turn" => turns, "full" => full,
            "all" => faces.Concat(busts).Concat(full),
            _ => [faces.Concat(busts).Concat(turns).Concat(full).Single(v => v.Name == selection)]
        };
    }

    /// <summary>Builds once, then captures selected views or a live test orbit.</summary>
    public void Run(string[] args, Func<StudioParts, bool, AnimeCharacter> build, Action<AibouHostBuilder, uint> configure)
    {
        string? Option(string flag)
        {
            int index = Array.IndexOf(args, flag);
            return index < 0 ? null : args.ElementAtOrDefault(index + 1) ?? throw new ArgumentException($"Missing {flag} value.");
        }
        Stopwatch clock = Stopwatch.StartNew();
        bool preview = args.Contains("--preview");
        string output = Path.GetFullPath(Option("--out") ?? Path.Combine("artifacts", Name));
        Directory.CreateDirectory(output);
        PartCache cache = new(Path.Combine(output, "cache"), preview);
        AnimeCharacter character = build(new(cache, build.Method.Module.Assembly, Option("--rebuild")), preview);
        Console.WriteLine($"{cache.Built} built, {cache.Reused} reused; {character.Mesh.Indices.Length / 3} triangles; {clock.Elapsed.TotalSeconds:F2}s");
        int size = int.Parse(Option("--size") ?? (preview ? "512" : "1000"), CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        PhotoStudio studio = new() { Size = size, SamplesPerAxis = preview ? 1 : 2, OutlinePixels = Math.Max(1.65f, size / 430f) };
        string? sheet = Option("--sheet");
        if (sheet is not null && Path.GetExtension(sheet).Equals(".webp", StringComparison.OrdinalIgnoreCase))
        {
            sheet = Photo.ConvertSheet(sheet, Path.Combine(output, "drawing.png"));
        }
        string selection = Option("--view") ?? "face0";
        float blink = float.Parse(Option("--blink") ?? "0", CultureInfo.InvariantCulture);
        float smile = float.Parse(Option("--smile") ?? "0", CultureInfo.InvariantCulture);
        int samples = args.Contains("--supersample") && selection != "live" ? 2 : 1;
        using GpuStudio? gpu = args.Contains("--gpu") || selection == "live" ? new((uint)size, character, configure, samples) : null;
        if (selection == "live")
        {
            gpu!.Live(new("live", 0, Turn.X, Turn.Y), output);
        }
        else
        {
            foreach (StudioView view in Views(selection))
            {
                Photo shot = gpu?.Shoot(view, blink, smile) ?? Proof(studio, view, character, blink, smile);
                string path = Path.Combine(output, view.Name);
                shot.Save(path + ".png");
                string comparison = sheet is not null && view.Height <= Bust.Y ? Sheet.Compare(view, shot, sheet, path + "-compare.png") : "";
                Console.WriteLine($"{view.Name}: {view.Height * 1000 / size:F3} mm/px{comparison}");
            }
        }
        Console.WriteLine($"{clock.Elapsed.TotalSeconds:F2}s total; {output}");
    }

    private static Photo Proof(PhotoStudio studio, StudioView view, AnimeCharacter character, float blink, float smile)
    {
        Vector4 pose = AnimeCharacter.Pose(view.Direction, blink, smile);
        Float4 controls = new(pose.X, pose.Y, pose.Z, pose.W);
        Vector4 weights = AnimeCharacter.Weights(pose.X);
        AibouMesh source = character.Mesh;
        AibouVertex[] vertices = [.. source.Vertices];
        float profile = AnimeCharacter.ProfileWeight(pose.X);
        for (int i = 0; i < vertices.Length; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                vertices[i].Position += source.MorphTargets[j].PositionDeltas[i] * weights[j];
            }
            vertices[i].Position += source.MorphTargets[4].PositionDeltas[i] * profile;
            Vector3 rest = source.Vertices[i].Position;
            Vector3 p = vertices[i].Position;
            Vector2 uv = vertices[i].TexCoord;
            Float3 arc = AnimeSurface.Displace(new(rest.X, rest.Y, rest.Z), new(p.X, p.Y, p.Z),
                default, new(uv.X, uv.Y), 0, controls, default, default, default);
            vertices[i].Position += new Vector3(arc.x, arc.y, arc.z);
        }
        Float3 Shade(SurfaceValues surface, LightValues light)
        {
            Vector4 marks = character.Landmarks;
            Vector3 skin = character.SkinShade;
            Vector3 cloth = character.ClothShade;
            surface.Custom0 = controls;
            surface.Custom1 = new(marks.X, marks.Y, marks.Z, marks.W);
            surface.Custom2 = new(skin.X, skin.Y, skin.Z, 1);
            surface.Custom3 = new(cloth.X, cloth.Y, cloth.Z, 0);
            Float4 drawn = default;
            if (surface.TexCoord1.x > 3.5f)
            {
                Float3 uv = AnimeSurface.Lookup(surface);
                drawn = FaceDrawing.Sample(character.Atlas, new(uv.x, uv.y));
                drawn = new(drawn.xyz, drawn.w * uv.z);
            }
            light.AmbientIrradiance = default;
            return AnimeSurface.Light(AnimeSurface.Paint(surface, drawn), light);
        }
        return studio.Shoot(view, [Forms.Mesh(view.Name, vertices, source.Indices)], Shade);
    }
}

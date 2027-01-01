using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using Aibou.Content.Assets;
using Aibou.Modeling;
using Aibou.Modeling.Studio;
using Aibou.Rendering.Anime;
using Aibou.Shaders;
using Pilot;

string? Option(string flag)
{
    int index = Array.IndexOf(args, flag);
    return index < 0 ? null : args.ElementAtOrDefault(index + 1) ?? throw new ArgumentException($"Missing {flag} value.");
}

static string Revision(params string[] sources)
{
    Assembly assembly = typeof(Head).Assembly;
    return string.Concat(sources.Select(name =>
    {
        using Stream source = assembly.GetManifestResourceStream($"Pilot.{name}.cs") ?? throw new InvalidOperationException(name);
        return Convert.ToHexString(SHA256.HashData(source));
    }));
}

Stopwatch clock = Stopwatch.StartNew();
bool preview = args.Contains("--preview");
string output = Path.GetFullPath(Option("--out") ?? Path.Combine("artifacts", "pilot"));
Directory.CreateDirectory(output);
PartCache cache = new(Path.Combine(output, "cache"), preview);
string? force = Option("--rebuild");
string layout = $"{Features.Drawing.Origin}:{Features.Drawing.Extent}";
AibouMesh body = cache.Part("body", Revision("Body", "Torso"), () => Body.Build(cache), refresh: force == "body");
AibouMesh head = cache.Part("head", Revision("Head", "Skull") + layout, () => Head.Build(cache), refresh: force == "head");
AibouMesh hair = cache.Part("hair", Revision("Hair", "Locks", "Torso"), () => Hair.Build(cache), refresh: force == "hair");
Head.ShadeFringe(head, hair);
AibouMesh[] parts = [body, head, hair];
Rig rig = new();
int spine = rig.Add("Spine", new(0, 1.22f, .01f));
int neck = rig.Add("Neck", new(0, 1.374f, -.024f), spine);
int skull = rig.Add("Head", new(0, 1.446f, -.006f), neck);
foreach (AibouMesh part in parts)
{
    foreach (ref AibouVertex vertex in part.Vertices.AsSpan())
    {
        float t = part == body ? Head.Smooth(1.35f, 1.43f, vertex.Position.Y) : 1;
        rig.Bind(ref vertex, (spine, 1 - t), (part == body ? neck : skull, t));
    }
}
Console.WriteLine($"{cache.Built} built, {cache.Reused} reused; {parts.Sum(p => p.Indices.Length / 3)} triangles; {clock.Elapsed.TotalSeconds:F2}s");

int size = int.Parse(Option("--size") ?? (preview ? "512" : "1000"));
PhotoStudio studio = new() { Size = size, SamplesPerAxis = preview ? 1 : 2, OutlinePixels = Math.Max(1.65f, size / 430f) };
string? sheet = Option("--sheet");
if (sheet is not null && Path.GetExtension(sheet).Equals(".webp", StringComparison.OrdinalIgnoreCase))
{
    sheet = Photo.ConvertSheet(sheet, Path.Combine(output, "drawing.png"));
}
string selection = Option("--view") ?? "face0";
IEnumerable<StudioView> faces = StudioView.Orbit("face", [0, 30, 45, 60, 75, 90, -45], 1.554f, .32f);
IEnumerable<StudioView> busts = StudioView.Orbit("bust", [0, 90, 180, 45], 1.472f, .60f);
IEnumerable<StudioView> turns = StudioView.Orbit("turn", Enumerable.Range(0, 31).Select(i => i * 5), 1.517f, .40f);
StudioView[] full = [new("front", 0, .867785f, 1.762f), new("side", 90, .867785f, 1.762f),
    new("back", 180, .867785f, 1.762f), new("right", -90, .867785f, 1.762f)];
IEnumerable<StudioView> views = selection switch
{
    "face" => faces,
    "bust" => busts,
    "turn" => turns,
    "full" => full,
    "all" => faces.Concat(busts).Concat(full),
    _ => [faces.Concat(busts).Concat(turns).Concat(full).Single(v => v.Name == selection)]
};
using GpuStudio? gpu = args.Contains("--gpu") ? new GpuStudio((uint)size) : null;
foreach (StudioView view in views)
{
    float angle = Math.Abs(view.Degrees);
    float side = Math.Sign(view.Degrees) * Head.Smooth(18, 90, angle) * (1 - Head.Smooth(116, 168, angle));
    float slant = Math.Clamp(view.Direction.X / Math.Max(.45f, view.Direction.Z), -1.2f, 1.2f);
    FaceExpression expression = new(float.Parse(Option("--blink") ?? "0"), float.Parse(Option("--smile") ?? "0"),
        side, new(slant, (view.CenterY - 1.446f) * .27f), Head.Smooth(122, 132, angle));
    AibouTexture decal = Features.Pose(expression).Draw(expression, preview ? 640 : 1280);
    Float3 Shade(SurfaceValues surface, LightValues light)
    {
        Float4 drawn = surface.TexCoord1.x > 3.5f ? FaceDrawing.Sample(decal, surface.TexCoord) : default;
        return AnimeSurface.Light(AnimeSurface.Paint(surface, drawn), light);
    }
    Vector3 Deform(AibouVertex v) => (AnimeKind)(int)v.TexCoord1.X switch
    {
        AnimeKind.Face => Head.Turn(v, side),
        AnimeKind.Hair => Hair.Turn(v, side),
        _ => v.Position
    };
    Photo shot = gpu?.Shoot(view, parts, decal, Deform) ?? studio.Shoot(view, parts, Shade, Deform);
    string path = Path.Combine(output, view.Name);
    shot.Save(path + ".png");
    string comparison = "";
    if (sheet is not null && view.Height <= .6f)
    {
        // The sheet contains only four drawings. Never label an interpolated angle as ground truth.
        (string source, int x, int start, int end) = angle switch
        {
            < 22.5f => ("front", 286, 0, 550),
            < 67.5f => ("3/4", 1720, 1460, 2000),
            < 135 => ("side", 755, 550, 1000),
            _ => ("back", 1240, 1000, 1460)
        };
        Photo drawing = Photo.Crop(sheet, size, x, 580 - (view.CenterY - 1.442) / .000801, view.Height / .000801, view.Degrees < 0);
        // Wide shots can otherwise count the next portrait as part of this silhouette.
        if (view.Height > .4f)
        {
            for (int i = 0; i < size; i++)
            {
                double column = x + (i + .5 - size * .5) * view.Height / (.000801 * size);
                if (column >= start && column < end)
                {
                    continue;
                }
                for (int j = 0; j < size; j++)
                {
                    drawing.Pixels.AsSpan(0, 4).CopyTo(drawing.Pixels.AsSpan((j * size + i) * 4, 4));
                }
            }
        }
        double error = shot.Compare(drawing, path + "-compare.png");
        int row = (int)(size * (.5f - (1.537f - view.CenterY) / view.Height));
        (int left, int right) = shot.SpanAt(row);
        (int drawLeft, int drawRight) = drawing.SpanAt(row);
        float delta = (right - left - drawRight + drawLeft) * view.Height * 1000 / size;
        comparison = $"; drawing {source}{(view.Degrees < 0 ? " mirrored" : "")}, eye-level width Δ {delta:+0.0;-0.0;0} mm, RGB MAE {error:F1}";
    }
    Console.WriteLine($"{view.Name}: {view.Height * 1000 / size:F3} mm/px{comparison}");
}
Console.WriteLine($"{clock.Elapsed.TotalSeconds:F2}s total; {output}");

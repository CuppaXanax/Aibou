// Construction adapted from Anime Pilot models/boots.ts, belt.ts, holster.ts and pads.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;
using static Aibou.Modeling.Anime.DressForm;
using static Aibou.Modeling.HardSurface.Tooling;

namespace Aibou.Modeling.Anime;

public sealed partial class Wardrobe
{
    private void Plate(Vector3 center, Vector3 size, int color, Mount mount, int s, float yaw = 0, float roll = 0)
    {
        float edge = .17f * Math.Min(size.X, Math.Min(size.Y, size.Z));
        Add(Transform(Box(size, edge), Matrix4x4.CreateFromYawPitchRoll(yaw, 0, roll) * Matrix4x4.CreateTranslation(center)),
            color, mount, s, AnimeKind.Gear, .27f);
    }

    /// <summary>Tall lace-up boots. Foot sections: forward Z, centre X, half-width, upper and welt heights.</summary>
    public void Boots(double[][] shaft, double[][] foot, int pairs, int upper, int tongue, int heel, int eye, int cord, int flash)
    {
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 Leather(double a, double y, double ease = 0)
            {
                double pleat = .0026 * Math.Sin(207 * y + 1.3 * Math.Sin(a)) * Math.Exp(-Math.Pow((y - body.Ankle.Y - .03) / .027, 2));
                return Limb(shaft, s, a, y, ease + pleat);
            }
            double top = shaft[^1][0], bottom = shaft[0][0];
            Panel(bottom, top, 36, (a, y) => Leather(a, y), upper, Mount.Leg, s);
            Panel(top - .01, top, 3, (a, y) => Leather(a, y, .002), tongue, Mount.Leg, s);
            Add(Grid(12, 32, (u, v) => Leather((u - .5) * 1.31, double.Lerp(body.Ankle.Y, top, v), .0016),
                flip: s < 0), tongue, Mount.Leg, s, ink: .2f);
            foreach (int edge in new[] { -1, 1 })
            {
                Piping(Path(15, t => Leather(edge * .66, double.Lerp(body.Ankle.Y, top, t), .002)), .0017f, cord, Mount.Leg, s);
                for (int j = 0; j < pairs; j++)
                {
                    double y = double.Lerp(body.Ankle.Y + .023, top - .046, (double)j / (pairs - 1));
                    Vector3 p = Leather(edge * .44, y, .003);
                    Add(Transform(Torus(.0044f, .00125f, 10, 5), Matrix4x4.CreateRotationY(edge * s * .44f)
                        * Matrix4x4.CreateTranslation(p)), eye, Mount.Leg, s, AnimeKind.Gear, .1f);
                    if (j > 0)
                    {
                        double step = (top - body.Ankle.Y - .069) / (pairs - 1);
                        Piping(Path(6, t => Leather(edge * .44 * (1 - 2 * t), y - t * step, .005 + edge * .0009)),
                            .0025f, cord, Mount.Leg, s);
                    }
                }
            }
            double start = foot[0][0], end = foot[^1][0];
            Vector3 Shoe(double a, double z, double ease = 0)
            {
                double h = Table(foot, z, 3), baseY = Table(foot, z, 4);
                double width = Table(foot, z, 2) + ease;
                return new((float)(s * (Table(foot, z) + width * Math.Sin(a))),
                    (float)(baseY + (h - baseY) * Math.Pow(Math.Max(0, Math.Cos(a)), .62) + ease), (float)z);
            }
            Add(Grid(Steps(22), Steps(44), (u, v) => Shoe((u - .5) * Math.PI, double.Lerp(start, end, v)),
                flip: s > 0), upper, Mount.Leg, s);
            foreach (int edge in new[] { -1, 1 })
            {
                Add(Grid(22, 4, (u, v) =>
                {
                    Vector3 p = Shoe(edge * Math.PI / 2, double.Lerp(start, end, u), .002);
                    p.Y *= (float)v;
                    p.Y += (float)(.025 * Math.Exp(-Math.Pow((p.Z - .009) / .032, 2)) * (1 - v));
                    return p;
                }, flip: s * edge > 0), heel, Mount.Leg, s);
                Piping(Path(24, t => Shoe(edge * Math.PI / 2, double.Lerp(start, end, t), .002)), .002f, tongue, Mount.Leg, s);
            }
            Add(Grid(6, 32, (u, v) =>
            {
                double z = double.Lerp(start, end, v);
                Vector3 p = Shoe((u - .5) * Math.PI, z, .002);
                p.Y = (float)(.025 * Math.Exp(-Math.Pow((z - .009) / .032, 2)));
                return p;
            }, flip: s < 0), heel, Mount.Leg, s);
            Plate(new(s * body.Ankle.X, .022f, body.Ankle.Z - .009f), new(.071f, .044f, .065f), heel, Mount.Leg, s);
            Piping(Path(12, u => Shoe((u - .5) * Math.PI, end - .047, .001)), .0015f, tongue, Mount.Leg, s);
            Add(Grid(10, 3, (u, v) => Shoe((u - .5) * .99, end - .039 + v * .009, .002), flip: s > 0),
                flash, Mount.Leg, s, AnimeKind.Gear, .2f);
            Plate(Leather(0, body.Ankle.Y, .004), new(.018f, .023f, .007f), flash, Mount.Leg, s);
        }
    }

    /// <summary>Broad waist belt with keepers and a framed, offset buckle.</summary>
    public void Belt(float y, float width, float buckleAngle, int leather, int metal, int inlay)
    {
        Panel(y - width / 2, y + width / 2, 7, (a, h) => body.Trunk(a, h, .009), leather, Mount.Hip, columns: 56);
        foreach (int s in new[] { -1, 1 })
        {
            Piping(Path(40, t => body.Trunk(Math.Tau * t, y + s * width / 2, .009)), .0019f, inlay, Mount.Hip);
            foreach (double a in new[] { .25, 1.36, 2.3 })
            {
                Plate(body.Trunk(s * a, y, .011), new(.014f, width + .006f, .009f), metal, Mount.Hip, s, s * (float)a);
            }
        }
        Vector3 c = body.Trunk(buckleAngle, y, .016);
        Vector3 axis = new(MathF.Cos(buckleAngle), 0, -MathF.Sin(buckleAngle));
        Vector3 normal = new(MathF.Sin(buckleAngle), 0, MathF.Cos(buckleAngle));
        void Clip(float x, float dy, float depth, float w, float h, int color) =>
            Plate(c + width * (axis * x + Vector3.UnitY * dy + normal * depth), new(w * width, h * width, .007f), color, Mount.Hip, 1, buckleAngle);
        Clip(0, 0, 0, 1.47f, .77f, inlay);
        foreach (int edge in new[] { -1, 1 })
        {
            Clip(.69f * edge, 0, .08f, .10f, .84f, metal);
            Clip(.37f * edge, 0, .08f, .10f, .84f, metal);
            Clip(.53f * edge, -.37f, .08f, .26f, .10f, metal);
            Clip(.53f * edge, .37f, .08f, .26f, .10f, metal);
            Clip(-.095f, edge * .29f, .12f, .39f, .13f, metal);
            Clip(.225f, edge * .28f, .14f, .17f, .24f, metal);
        }
        Clip(.04f, 0, .15f, .57f, .38f, metal);
        Clip(-.12f, 0, .22f, .24f, .1f, leather);
    }

    /// <summary>Thigh strap, suspension ties, fitted angular sheath, auxiliary pouch and ribbed sidearm grip.</summary>
    public void Holster(int side, float height, float length, int strap, int caseColor, int trim, int metal, int accent)
    {
        int s = side;
        Vector3 anchor = Limb(body.Leg, s, 1.31, height, .019);
        Panel(height - .013, height + .013, 4, (a, y) => Limb(body.Leg, s, a, y, .004), strap, Mount.Leg, s);
        Plate(Limb(body.Leg, s, .24, height, .006), new(.029f, .024f, .009f), trim, Mount.Leg, s, .24f * s);
        foreach (int edge in new[] { -1, 1 })
        {
            Vector3 Tie(double u, double t)
            {
                Vector3 p = body.Trunk(s * (1.57 + edge * .82), body.Waist.Y - .037, .012);
                Vector3 q = Limb(body.Leg, s, 1.57 + edge * .2, height + length * .23, .016);
                Vector3 m = Limb(body.Leg, s, 1.57 + edge * .56, body.Hip.Y - .026, .014);
                return Curve([p, m, q], t) + new Vector3(0, (float)(u - .5) * .024f, (float)(u - .5) * edge * .014f);
            }
            Add(Grid(3, 18, Tie, flip: s * edge > 0), strap, Mount.Leg, s);
            foreach (float t in new[] { .22f, .36f, .50f, .64f })
            {
                Plate(Tie(.5, t), new(.007f, .006f, .007f), metal, Mount.Leg, s);
            }
        }
        Vector2[] profile = [new(-.036f, -.31f), new(0, -.52f), new(.035f, -.35f), new(.042f, .41f), new(-.042f, .35f)];
        Vector3 Local(float x, float y, float z) => anchor + new Vector3(s * z, y, -s * x);
        void Case(float scale, float depth, int paint)
        {
            var shape = profile.Select(p => p * new Vector2(scale, scale * length)).ToArray();
            Add(Transform(Bevel(shape, .026f * scale, .003f), Matrix4x4.CreateRotationY(s * MathF.PI / 2)
                * Matrix4x4.CreateTranslation(Local(0, 0, depth))), paint, Mount.Thigh, s, AnimeKind.Gear);
        }
        Case(1, 0, strap);
        Case(.86f, .004f, caseColor);
        Plate(Local(-s * .009f, .445f * length, .001f), new(.032f, .112f, .048f), trim, Mount.Thigh, s, roll: s * .12f);
        for (int j = 0; j < 6; j++)
        {
            Plate(Local(-s * .009f, .46f * length + j * .007f, .018f - j * .0006f), new(.005f, .003f, .035f), strap, Mount.Thigh, s);
        }
        Plate(Local(0, .27f * length, .023f), new(.008f, .095f, .016f), strap, Mount.Thigh, s);
        Plate(Local(0, .20f * length, .029f), new(.005f, .018f, .018f), metal, Mount.Thigh, s);
        Vector3 can = Local(s * .063f, -.015f, -.004f);
        void Ring(float y, float r, float h, int color) => Add(Transform(Cylinder(r, h, 16),
            Matrix4x4.CreateRotationX(MathF.PI / 2) * Matrix4x4.CreateTranslation(can + y * Vector3.UnitY)),
            color, Mount.Thigh, s, AnimeKind.Gear, .23f);
        Ring(0, .018f, .108f, trim);
        Ring(.055f, .019f, .011f, strap);
        Ring(.064f, .013f, .008f, metal);
        Ring(.07f, .01f, .006f, accent);
        foreach (float y in new[] { -.046f, .03f })
        {
            Ring(y, .020f, .011f, strap);
            Plate(can + new Vector3(-s * .005f, y, .019f), new(.024f, .011f, .021f), strap, Mount.Thigh, s);
        }
    }

    /// <summary>Overlapping domed pauldrons fitted to the upper arm with rolled contrasting rims.</summary>
    public void ShoulderPads(Vector3 radius, int layers, int enamel, int edging)
    {
        foreach (int s in new[] { -1, 1 })
        {
            for (int layer = 0; layer < layers; layer++)
            {
                Vector3 ShellAt(double u, double v)
                {
                    double a = (u - .5) * 4.1, b = .03 + v * 1.51;
                    Vector3 q = new((float)(Math.Cos(a) * Math.Sin(b)), (float)Math.Cos(b), (float)(Math.Sin(a) * Math.Sin(b)));
                    Vector3 p = body.Shoulder + radius * (q * (1 - layer * .05f) + new Vector3(.12f * layer, -.41f * layer, 0));
                    return p with { X = s * p.X };
                }
                Add(Grid(26, 12, ShellAt, flip: s < 0), enamel, Mount.Shoulder, s, AnimeKind.Gear);
                Piping(Path(28, t => ShellAt(t, 1)), .004f, edging, Mount.Shoulder, s);
                Piping(Path(16, t => ShellAt(.5, t)), .002f, edging, Mount.Shoulder, s);
            }
        }
    }

    /// <summary>Gathered neckcloth with overlapping folded tails and central brooch.</summary>
    public void Cravat(float width, float length, int silk, int gold, int stone)
    {
        float top = body.Neck.Y + .018f;
        Panel(top - .025, top + .012, 7, (a, y) => body.Trunk(a, y, .008), silk, Mount.Trunk);
        foreach (int s in new[] { -1, 1 })
        {
            Add(Grid(22, 28, (u, v) =>
            {
                double y = top - (length + s * .014) * v + .035 * Math.Pow(v, 5) * Math.Abs(u - .5);
                double x = ((u - .5) * (.48 + v * .24) + s * .21 * v) * width;
                return body.Trunk(Math.Asin(Math.Clamp(x / Table(body.Torso, y), -.96, .96)), y,
                    .014 + s * .004 + .005 * Math.Cos(12 * u + v));
            }, flip: true), silk, Mount.Trunk, s, detail: (vertices, i) =>
            {
                ref var v = ref vertices[i];
                float shade = HeadShape.Smooth(.25f, .9f, MathF.Cos(v.TexCoord.X * 12 + v.TexCoord.Y));
                v.Color *= new Vector4(new Vector3(1 - shade * .25f), 1);
            });
        }
        Vector3 p = body.Trunk(0, top - .023, .029);
        Plate(p, new(.042f, .042f, .01f), gold, Mount.Trunk, 1, roll: .785f);
        Plate(p + Vector3.UnitZ * .007f, new(.031f, .031f, .008f), stone, Mount.Trunk, 1, roll: .785f);
    }

    /// <summary>Curved sabre in a belted scabbard. Set draw above zero to slide it along the local hilt axis.</summary>
    public void Sabre(int side, float length, float rake, int leather, int metal, int blade, float draw = 0)
    {
        int s = side;
        Vector3 anchor = body.Trunk(s * 1.08, body.Hips.Y + .018, .024);
        Vector3 direction = Vector3.Normalize(new Vector3(.19f * s, -MathF.Cos(rake), -MathF.Sin(rake)));
        anchor.Z += .03f;
        Vector3 edge = new(0, -MathF.Sin(rake), MathF.Cos(rake));
        Vector3 Point(float t) => anchor + length * (t * direction - .09f * t * t * edge);
        Vector3[] path = Path(5, t => Point((float)t));
        void Fit(AibouMesh mesh, int color) => Add(mesh, color, Mount.Hip, s, AnimeKind.Gear, .38f);
        Fit(Sweep(Chamfer(Rectangle(.022f, .044f), .004f), path, 20, edge), leather);
        foreach (float t in new[] { 0, .17f, .89f, .96f })
        {
            Fit(Sweep(Chamfer(Rectangle(.026f, .048f), .005f), [Point(t), Point(t + .04f)], 2, edge), metal);
        }
        Vector3 shift = -direction * draw;
        Fit(Sweep([new(-.004f, 0), new(0, -.016f), new(.004f, 0), new(0, .016f)],
            [.. path.Select(p => p + shift)], 20, edge), blade);
        Vector3 grip = anchor + shift;
        Fit(Tube([grip, grip - direction * .182f], 9, 14, _ => .014), leather);
        Fit(Tube([grip - edge * .07f, grip + edge * .077f], 5, 12, _ => .01), metal);
        Fit(Tube([grip + edge * .07f, grip + edge * .073f - direction * .114f, grip - direction * .174f], 18, 10, _ => .006), metal);
        for (int j = 0; j < 8; j++)
        {
            Vector3 p = grip - direction * (.016f + .023f * j);
            Fit(Tube([p, p - direction * (j == 7 ? .014f : .003f)], 2, 12, _ => j == 7 ? .021 : .015), metal);
        }
        foreach (float t in new[] { .015f, .12f })
        {
            Vector3 buckle = body.Trunk(s * (.65 + t * 2), body.Waist.Y - .037, .014);
            Vector3 end = Point(t);
            Vector3 sag = Vector3.Lerp(buckle, end, .5f) + new Vector3(0, -.012f, .01f);
            Piping([buckle, sag, end], .0055f, leather, Mount.Hip, s);
            Fit(Transform(Torus(.014f, .003f, 16, 6), Matrix4x4.CreateTranslation(end + Vector3.UnitZ * .018f)), metal);
        }
    }
}

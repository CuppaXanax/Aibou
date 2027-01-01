// Adapted from Anime Pilot models/torso.ts, trousers.ts, coat.ts and hands.ts (MIT).
using System.Numerics;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;
using static Aibou.Modeling.Anime.DressForm;
using static Aibou.Modeling.HardSurface.Tooling;

namespace Aibou.Modeling.Anime;

public sealed partial class Wardrobe
{
    /// <summary>Bare midriff and shoulders, sleeveless top with raised neck, armhole binding and chest webbing.</summary>
    public void Halter(float hem, float collar, int skin, int cloth, int trim, int webbing, int buckle)
    {
        double bottom = Math.Max(body.Torso[0][0], body.Hips.Y + .05);
        Panel(bottom, hem + .008, 28, (a, y) => body.Trunk(a, y), skin, Mount.Trunk, kind: AnimeKind.Skin,
            detail: (vertices, i) =>
            {
                ref var v = ref vertices[i];
                float shadow = HeadShape.Smooth(hem - .021f, hem, v.Position.Y);
                v.Color *= new Vector4(1, 1 - .32f * shadow, 1 - .31f * shadow, 1);
            });
        float navel = body.Waist.Y + .36f * (hem - body.Waist.Y);
        Add(Tube([body.Trunk(0, navel - .01), body.Trunk(0, navel), body.Trunk(0, navel + .012)], 8, 8,
            t => .002 * Math.Sin(Math.PI * t)), 0xb9786b, Mount.Trunk, ink: 0);
        Panel(hem, collar, 48, (a, y) =>
        {
            Vector3 p = body.Trunk(a, y, .0015);
            p.Y -= .011f * (float)Math.Cos(a) * HeadShape.Smooth(collar - .04f, collar, (float)y);
            p.Z -= .006f * (float)Math.Exp(-Math.Pow(a < Math.PI ? a / .19 : (a - Math.Tau) / .19, 2)
                - Math.Pow((y - body.Bust.Y) / .05, 2));
            return p;
        }, cloth, Mount.Trunk, columns: 60, detail: (vertices, i) =>
        {
            ref var v = ref vertices[i];
            Vector3 p = v.Position;
            float fold = body.Bust.Y - .008f + .013f * MathF.Sin(46 * Math.Abs(p.X));
            float clear = HeadShape.Smooth(fold - .004f, fold + .005f, p.Y);
            v.TexCoord1.Y = .89f;
            v.Color *= new Vector4(new Vector3(.59f + .41f * clear), 1);
        });
        Panel(collar - .005, collar + .001, 3, (a, y) =>
        {
            Vector3 p = body.Trunk(a, y, .002);
            p.Y -= .011f * (float)Math.Cos(a);
            return p;
        }, trim, Mount.Trunk);
        Panel(collar - .025, collar + .05, 10, (a, y) => body.Trunk(a, y, -.006), skin, Mount.Trunk, kind: AnimeKind.Skin);
        Panel(hem, hem + .036, 6, (a, y) => body.Trunk(a, y, .004), webbing, Mount.Trunk);
        Panel(hem, hem + .005, 3, (a, y) => body.Trunk(a, y, .005), trim, Mount.Trunk);
        foreach (int s in new[] { -1, 1 })
        {
            Panel(body.Arm[0][0], body.Arm[^1][0], 38, (a, y) => Limb(body.Arm, s, a, y), skin, Mount.Arm, s, AnimeKind.Skin);
            Vector3 Strap(double t, double width)
            {
                double y = double.Lerp(body.Bust.Y - .047, body.Shoulder.Y + .014, Math.Sin(t * Math.PI));
                double a = double.Lerp(.76, 2.39, t) + width;
                Vector3 p = body.Trunk(s * a, y, .006);
                p.X = s * (float)(.77 * Table(body.Torso, body.Shoulder.Y) + .08 * width + .006 * Math.Sin(t * Math.PI));
                double x = p.X / (Table(body.Torso, y) + .007);
                p.Z = (float)(Table(body.Torso, y, 3) + (Table(body.Torso, y, 2) + .007)
                    * Math.Sqrt(Math.Max(0, 1 - x * x)) * Math.Tanh((.5 - t) * 18));
                return p;
            }
            Add(Grid(5, 36, (u, v) => Strap(v, (u - .5) * .28), flip: s < 0), webbing, Mount.Trunk);
            foreach (int edge in new[] { -1, 1 })
            {
                Piping(Path(18, t => Strap(t, edge * .14)), .0016f, trim, Mount.Trunk);
            }
            foreach (float t in new[] { .28f, .36f })
            {
                Plate(Strap(t, 0) + Vector3.UnitZ * .003f, new(.025f, .007f, .005f), buckle, Mount.Trunk, s, yaw: .53f * s);
            }
            Plate(body.Trunk(s * .52, hem + .018, .005), new(.008f, .031f, .005f), buckle, Mount.Trunk, s, yaw: s * .38f);
        }
    }

    /// <summary>Shaped trousers with eased seat, inlaid thigh panels, creases and pressed knee plates.</summary>
    public void Breeches(float waist, float cuff, int cloth, int panel, int seam, int pad, int metal)
    {
        double rise = body.Hip.Y - .042;
        Panel(rise, waist, 18, (a, y) =>
        {
            Vector3 p = body.Trunk(a, y, .002);
            float t = HeadShape.Smooth((float)rise + .037f, (float)rise, (float)y);
            p.Z = float.Lerp(p.Z, body.Hip.Z, t * .76f);
            p.Y += .036f * t * Math.Abs((float)Math.Sin(a));
            return p;
        }, cloth, Mount.Trunk, columns: 52, detail: (vertices, i) =>
        {
            ref var v = ref vertices[i];
            v.Normal = Unit(new(v.Position.X, 0, v.Position.Z - body.Hip.Z), Vector3.UnitZ);
            v.TexCoord1.Y = .64f;
        });
        Piping(Path(10, t => body.Trunk(.075, double.Lerp(body.Hips.Y + .004, waist, t), .003)), .0008f, seam, Mount.Trunk);
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 Leg(double a, double y, double offset = 0)
            {
                double fold = Math.Exp(-Math.Pow((y - body.Knee.Y) / .035, 2)) * .002 * (1 - Math.Cos(a))
                    * Math.Sin(y * 223 + 1.8 * Math.Sin(a));
                return Limb(body.Leg, s, a, y, offset + fold);
            }
            Panel(cuff, body.Leg[^1][0], 56, (a, y) => Leg(a, y), cloth, Mount.Leg, s,
                detail: (vertices, i) =>
                {
                    ref var v = ref vertices[i];
                    float u = v.TexCoord.X;
                    float t = v.TexCoord.Y;
                    float line = HeadShape.Smooth(.037f, 0, Math.Abs(u - .064f + .012f * MathF.Sin(t * 4)));
                    float sheen = .84f + .31f * line + .12f * MathF.Cos(8 * u);
                    v.Color *= new Vector4(new Vector3(sheen), 1);
                    v.TexCoord1.Y = .44f + .10f * MathF.Cos(u * 11);
                });
            Add(Grid(12, 26, (u, v) => Leg(1.36 + .78 * u - .35 * v, double.Lerp(body.Knee.Y + .012, rise - .06 * u, v), .0012),
                flip: s < 0), panel, Mount.Leg, s, ink: .16f);
            Piping(Path(18, t => Leg(1.36 - .35 * t, double.Lerp(body.Knee.Y + .012, rise, t), .0016)), .00085f, seam, Mount.Leg, s);
            Add(Grid(16, 4, (u, v) => Leg(.2 + 1.7 * u, body.Hip.Y - .165 + .103 * u + .026 * v * Math.Sin(Math.PI * u), .0018),
                flip: s < 0), seam, Mount.Leg, s, ink: .08f);
            Vector3 knee = Leg(0, body.Knee.Y, .004);
            Vector2[] outline = [new(-.017f, -.074f), new(.017f, -.074f), new(.033f, .01f),
                new(.021f, .07f), new(-.021f, .07f), new(-.033f, .01f)];
            Add(Transform(Bevel(outline, .011f, .002f), Matrix4x4.CreateTranslation(knee)), pad, Mount.Leg, s, AnimeKind.Gear);
            void ScalePlate(float w, float h, float y, float z, int color)
            {
                Vector2[] rim = [new(-w * .64f, -h), new(w * .62f, -h), new(w, .23f * h),
                    new(.59f * w, h), new(-.6f * w, h), new(-w, .23f * h)];
                Add(Transform(Bevel(rim, .009f, .002f), Matrix4x4.CreateTranslation(knee + new Vector3(0, y, z))),
                    color, Mount.Leg, s, AnimeKind.Gear, .32f);
            }
            ScalePlate(.032f, .041f, -.031f, .007f, seam);
            ScalePlate(.036f, .032f, .004f, .014f, pad);
            ScalePlate(.025f, .019f, .012f, .021f, panel);
            Plate(knee + new Vector3(.029f * s, -.01f, .019f), new(.013f, .021f, .01f), metal, Mount.Leg, s, roll: -.54f * s);
        }
    }

    /// <summary>Glove palm in wrist-local sections and individually skinned, curved fingers.</summary>
    public void Gloves(double[][] palm, int leather, int thread)
    {
        foreach (int s in new[] { -1, 1 })
        {
            string prefix = s > 0 ? "Left" : "Right";
            Vector3 Hand(Vector3 q) => (body.Wrist + q) * new Vector3(s, 1, 1);
            Panel(palm[0][0], palm[^1][0], 26, (a, y) => Hand(Limb(palm, 1, a, y)), leather, Mount.Hand, s);
            int wrist = bones[prefix + "Hand"];
            for (int f = 0; f < body.Fingers.Length; f++)
            {
                Vector3[] path = [.. body.Fingers[f].Select(Hand)];
                float radius = body.FingerRadii[f];
                int first = bones[$"{prefix}Finger{f}_0"];
                Add(Tube(path, Steps(20), Steps(12), t => radius * (1 - .23 * t + .04 * Math.Cos(t * Math.Tau * 3))
                    * Math.Sqrt(1 - Math.Pow(Math.Max(0, (t - .88) / .121), 2))), leather, Mount.Hand, s, ink: .34f,
                    detail: (vertices, i) =>
                    {
                        ref var v = ref vertices[i];
                        float index = v.TexCoord.Y * (path.Length - 1);
                        int j = Math.Min((int)(index + .5f), path.Length - 2);
                        float t = HeadShape.Smooth(j - .25f, j + .25f, index);
                        bones.Bind(ref v, (j == 0 ? wrist : first + j - 1, 1 - t), (first + j, t));
                    });
                if (f > 0)
                {
                    Piping(Path(7, t =>
                    {
                        double y = double.Lerp(-.055, -.006, t);
                        return Hand(Limb(palm, 1, 1.57 + (f - 2.5) * (.45 - .24 * t), y, .0004));
                    }), .0007f, thread, Mount.Hand, s, 0);
                }
            }
        }
    }

    /// <summary>Open coat halves, fitted waist strap and folded lapels. Rows: Y, front X/Z, side X/Z, back depth.</summary>
    public void Coat(double[][] cut, float hemDrop, float belt, int wool, int lining, int seam, int tape)
    {
        foreach (int s in new[] { -1, 1 })
        {
            Vector3 Cloth(double u, double y, double offset = 0)
            {
                double a = u * Math.PI * .72 + .28 * Math.PI;
                double front = Table(cut, y, 2), side = Table(cut, y, 4);
                double flare = HeadShape.Smooth(belt + .06f, (float)cut[0][0], (float)y);
                double pleat = (.007 + .018 * flare) * Math.Sin(22 * u + 2.2 * y) * Math.Sin(Math.PI * u);
                double width = Table(cut, y, 3) + pleat + offset;
                double x = width * Math.Sin(a) + (Table(cut, y) - width * Math.Sin(.28 * Math.PI)) * Math.Pow(1 - u, 8);
                double z = side + Math.Cos(a) * (a < Math.PI / 2 ? (front - side) / Math.Cos(.28 * Math.PI)
                    : side - Table(cut, y, 5) + offset + pleat);
                float gather = HeadShape.Smooth(body.Bust.Y, (float)cut[^1][0], (float)y);
                z += .029f * gather * u;
                double arch = .035 * gather * Math.Sin(Math.PI * u);
                return new((float)(s * x), (float)(y - arch - hemDrop * flare * Math.Pow(1 - u, 2)), (float)z);
            }
            double bottom = cut[0][0], top = cut[^1][0];
            Vector3 Surface(double u, double v) => Cloth(u, double.Lerp(bottom, top, v));
            Add(Grid(Steps(40), Steps(68), Surface, flip: s < 0), wool, Mount.Coat, s,
                detail: (vertices, i) =>
                {
                    ref var v = ref vertices[i];
                    float t = v.TexCoord.Y;
                    float pleat = MathF.Cos(v.TexCoord.X * 24 + t * 2.2f);
                    v.TexCoord1.Y = .71f + .22f * pleat;
                });
            Add(Grid(Steps(38), Steps(58), (u, v) => Cloth(u, double.Lerp(bottom, top, v), -.003),
                flip: s > 0), lining, Mount.Coat, s, ink: 0);
            Piping(Path(32, v => Surface(0, v)), .0018f, seam, Mount.Coat, s);
            Piping(Path(32, u => Surface(u, 0)), .0015f, seam, Mount.Coat, s);
            Piping(Path(32, v => Surface(1, v)), .001f, seam, Mount.Coat, s);
            Piping(Path(32, u => Surface(u, 1)), .002f, seam, Mount.Coat, s);
            foreach (double start in s > 0 ? new[] { .16, .48, .8, .96 } : new[] { .24, .57, .87 })
            {
                Add(Grid(4, 16, (u, v) =>
                {
                    double length = .167 + .163 * Math.Abs(Math.Sin(start * 13 + s));
                    double a = start - (.076 + .043 * s) * v * v + u * .047 * Math.Sin(v * Math.PI);
                    return Cloth(a, belt - length * v, .002);
                }, flip: s > 0), lining, Mount.Coat, s, ink: 0);
            }
            Add(Grid(32, 4, (u, v) => Cloth(u, belt + v * .037, .006), flip: s < 0), tape, Mount.Coat, s);
            foreach (double h in new[] { belt, belt + .037 })
            {
                Piping(Path(32, u => Cloth(u, h, .007)), .0014f, seam, Mount.Coat, s);
            }
            foreach (double u in new[] { .23, .69 })
            {
                Add(Grid(5, 6, (x, y) => Cloth(u + x * .042, belt - .006 + y * .05, .009), flip: s < 0),
                    seam, Mount.Coat, s);
            }
            Vector3 Fold(double u, double v)
            {
                float t = (float)v;
                Vector3 edge = Cloth(.04 + u * .6, top - .025 * u);
                Vector3 point = Cloth(0, body.Chest.Y - .045 + .063 * u);
                Vector3 tip = new(s * (body.Shoulder.X + .116f - .052f * (float)u),
                    body.Shoulder.Y - .102f + .073f * (float)u, body.Shoulder.Z - .064f + .104f * (float)u);
                Vector3 q = t < .62f ? Vector3.Lerp(point, tip, t / .62f) : Vector3.Lerp(tip, edge, (t - .62f) / .38f);
                q.Y += .044f * MathF.Sin(MathF.PI * Math.Min(1, t / .62f));
                q.Z += .078f * MathF.Sin(MathF.PI * Math.Min(1, t / .74f));
                return q;
            }
            Add(Grid(18, 50, Fold, flip: s > 0), wool, Mount.Lapel, s, open: .86f);
            Vector3 Collar(double u, double v)
            {
                Vector3 p = Cloth(.28 + .72 * u, top - .067 + .084 * v, .012 + .022 * v);
                p.Y += (float)(.033 * (1 - u) * v);
                return Vector3.Lerp(Fold(v, .62), p, HeadShape.Smooth(0, .38f, (float)u));
            }
            Add(Grid(36, 6, Collar, flip: s < 0), wool, Mount.Trunk, s, open: .8f);
            foreach (double v in new[] { 0, .74, 1 })
            {
                Piping(Path(28, u => Collar(u, v)), .0013f, seam, Mount.Trunk, s);
            }
            Add(Grid(20, 7, (u, v) => Vector3.Lerp(Fold(0, .62 + u * .38), Cloth(.05 + .34 * u, top - .092), (float)v),
                flip: s < 0), wool, Mount.Lapel, s);
            Add(Grid(20, 10, (u, v) =>
            {
                Vector3 q = Vector3.Lerp(Fold(1, .62 + .38 * u), Cloth(.19 + u * .48, top), (float)v);
                q.Y += .019f * (float)Math.Sin(v * Math.PI);
                return q;
            }, flip: s > 0), wool, Mount.Lapel, s);
            foreach (double u in new[] { 0, .28, 1 })
            {
                Piping(Path(28, t => Fold(u, t)), .0012f, seam, Mount.Lapel, s);
            }
        }
    }

    /// <summary>Detached sleeves with compression folds, rolled cuffs, optional asymmetric armband and cross-ties.</summary>
    public void Sleeves(double[][] sleeve, float cuff, float band, int bandSide, int cloth, int seam, int patch, int lace, int snap)
    {
        foreach (int s in new[] { -1, 1 })
        {
            double low = sleeve[0][0], high = sleeve[^1][0];
            Vector3 Sleeve(double a, double y, double ease = 0)
            {
                double fold = .0024 * Math.Cos(4 * a + 24 * y + s) + .003 * Math.Exp(-Math.Pow((y - body.Elbow.Y) / .075, 2))
                    * Math.Sin(y * 81 + 1.8 * Math.Sin(a) + s);
                return Limb(sleeve, s, a, y, ease + fold);
            }
            Panel(low, high, 40, (a, y) => Sleeve(a, y), cloth, Mount.Arm, s);
            foreach (int d in new[] { -1, 1 })
            {
                foreach (double a in new[] { -.53, 1.07, 2.79 })
                {
                    Add(Grid(4, 12, (u, v) => Sleeve(a + s * .29 + d * .59 * v + u * .43 * Math.Sin(Math.PI * v),
                        body.Elbow.Y - .012 + d * (.014 + (.071 + s * .019) * v), .0016), flip: s * d < 0),
                        seam, Mount.Arm, s, ink: 0, open: .76f);
                }
            }
            Panel(low - .01, low + cuff, 8, (a, y) => Limb(sleeve, s, a, y, .008), cloth, Mount.Arm, s);
            Add(Grid(36, 3, (u, v) =>
            {
                Vector3 p = Limb(sleeve, s, u * Math.Tau, low - .01, .008);
                Vector3 q = body.Wrist with { X = s * body.Wrist.X };
                return Vector3.Lerp(p, q, (float)v);
            }, wrap: true, flip: s > 0), seam, Mount.Arm, s, ink: .1f);
            Add(Grid(36, 4, (u, v) =>
                Vector3.Lerp(Sleeve(u * Math.Tau, high), Limb(body.Arm, s, u * Math.Tau, high, -.002), (float)v),
                wrap: true, flip: s < 0), seam, Mount.Arm, s, ink: .1f);
            foreach (double y in new[] { low - .01, low + cuff, high })
            {
                Piping(Path(28, t => y == high ? Sleeve(t * Math.Tau, y) : Limb(sleeve, s, t * Math.Tau, y, .008)),
                    .0017f, seam, Mount.Arm, s);
            }
            Vector3 Tab(double u, double v) => Limb(sleeve, s, .34 + u * 2.27, low + .01 + .021 * v,
                .008 + .0023 * Math.Min(1, Math.Sin(Math.PI * u) * 6));
            Add(Grid(32, 4, Tab, flip: s < 0), cloth, Mount.Arm, s, ink: 0);
            foreach (double v in new[] { 0, 1 })
            {
                Piping(Path(18, t => Tab(t, v)), .00085f, seam, Mount.Arm, s);
            }
            foreach (double a in new[] { .51, 2.43 })
            {
                Plate(Limb(sleeve, s, a, low + .02, .013), new(.012f, .012f, .006f), snap, Mount.Arm, s, yaw: s * (float)a);
            }
            if (s == bandSide)
            {
                Vector3 Band(double a, double y) => Sleeve(a, y + .005 * Math.Cos(a), .0019);
                Panel(high - band, high, 15, Band, patch, Mount.Arm, s, columns: 48);
                Piping(Path(30, t => Band(t * Math.Tau, high - band)), .0015f, patch, Mount.Arm, s);
                for (int j = 0; j <= 2; j++)
                {
                    foreach (int edge in new[] { -1, 1 })
                    {
                        float angle = 1.38f + edge * .47f;
                        Vector3 point = Sleeve(angle, high - band - .016 - j * .051, .002f);
                        Add(Transform(Torus(.0055f, .0016f, 14, 6), Matrix4x4.CreateRotationY(s * angle)
                            * Matrix4x4.CreateTranslation(point)), snap, Mount.Arm, s, AnimeKind.Gear);
                    }
                }
                for (int j = 0; j < 2; j++)
                {
                    foreach (int d in new[] { -1, 1 })
                    {
                        Piping(Path(16, t => Sleeve(1.38 + d * (t - .5) * .94, high - band - .016 - (j + t) * .051,
                            -.002 + (.01 + d * .0027) * Math.Min(1, 4 * Math.Sin(Math.PI * t)))),
                            .0033f, lace, Mount.Arm, s);
                    }
                }
            }
        }
    }
}

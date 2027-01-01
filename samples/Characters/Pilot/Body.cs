using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Modeling;
using Aibou.Modeling.Anime;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;

namespace Pilot;

internal static class Body
{
    public static AibouMesh Build(PartCache cache)
    {
        List<AibouMesh> parts = [];
        void Add(AibouMesh mesh, int rgb, AnimeKind kind = AnimeKind.Cloth)
        {
            Vector3 color = FaceDrawing.Linear(rgb);
            foreach (ref AibouVertex v in mesh.Vertices.AsSpan())
            {
                v.Color = new(color, .7f);
                v.TexCoord1 = new((float)kind, .55f);
            }
            parts.Add(mesh);
        }
        void Section(double low, double high, int color, AnimeKind kind = AnimeKind.Cloth)
        {
            Add(Grid(cache.Steps(52), cache.Steps(32), (u, v) =>
            {
                double y = double.Lerp(low, high, v);
                double collar = high > 1.4 ? Math.Pow(v, 8) * (.009 - .011 * Math.Cos(u * Math.Tau)) : 0;
                return new((float)(Table(Torso.Sections, y) * Math.Sin(u * Math.Tau)), (float)(y + collar),
                    (float)(Table(Torso.Sections, y, 3) + Table(Torso.Sections, y, 2) * Math.Cos(u * Math.Tau)));
            }, wrap: true), color, kind);
        }
        Section(.818, .952, 0x343944);
        Section(.952, 1.113, 0xffdfcd, AnimeKind.Skin);
        Section(1.113, 1.435, 0x292d39);
        Add(Grid(cache.Steps(48), cache.Steps(28), (u, v) =>
        {
            double a = (2 * u - 1) * 1.73;
            double width = .161 + .085 * (1 - v);
            return new((float)(width * Math.Sin(a)), (float)(.39 + .79 * v - .14 * Math.Cos(a) * (1 - v)),
                (float)(-.052 - (.097 + .115 * (1 - v)) * Math.Cos(a)));
        }, flip: true), 0xe6e4ed);
        Add(Tube([new(0, 1.39f, -.017f), new(0, 1.51f, -.014f)], 12, 40, v => .038 + .007 * v), 0xf3c4b2, AnimeKind.Skin);
        Add(Grid(56, 3, (u, v) =>
        {
            double a = u * Math.Tau;
            return new((float)(.0455 * Math.Sin(a)), (float)(1.439 + .006 * v - .011 * Math.Cos(a)),
                (float)(-.017 + .046 * Math.Cos(a)));
        }, wrap: true), 0x191c25);
        foreach (float s in new[] { -1f, 1f })
        {
            Add(Solids.Carve(Solids.Ellipsoid(new(.13f * s, 1.317f, -.018f), new(.047f, .048f, .056f)),
                new(.13f * s - .07f, 1.254f, -.09f), new(.13f * s + .07f, 1.389f, .056f), cache.Cell(.006)),
                0xffdfcd, AnimeKind.Skin);
            Add(Tube([new(.121f * s, 1.34f, -.018f), new(.166f * s, 1.246f, -.023f), new(.191f * s, 1.14f, -.022f)],
                18, 24, t => .035 + .008 * Math.Sin(t * Math.PI)), 0xffdfcd, AnimeKind.Skin);
            Add(Tube([new(.165f * s, 1.23f, -.015f), new(.2f * s, 1.11f, -.02f), new(.238f * s, .915f, .012f)],
                22, 24, t => .058 - .019 * t), 0xeceaf2);
            Add(Tube([new(.238f * s, .93f, .015f), new(.249f * s, .861f, .019f), new(.258f * s, .783f, .030f)],
                18, 20, t => .031 * Math.Sqrt(1.01 - t * t)), 0x292b34);
            Add(Tube([new(.078f * s, .90f, .02f), new(.076f * s, .712f, .015f), new(.076f * s, .506f, .012f)],
                20, 28, t => .071 - .029 * t), 0x37404f);
            Add(Tube([new(.076f * s, .524f, .012f), new(.071f * s, .382f, -.016f), new(.063f * s, .08f, -.03f)],
                22, 28, t => .041 + .009 * Math.Sin(t * Math.Tau)), 0x282b36);
            Add(Solids.Carve(Solids.Ellipsoid(new(.063f * s, .046f, .039f), new(.049f, .046f, .11f)),
                new(.063f * s - .07f, -.02f, -.09f), new(.063f * s + .07f, .12f, .17f), cache.Cell(.006)),
                0x262934, AnimeKind.Gear);
        }
        return Join("Blockout", [.. parts]);
    }
}

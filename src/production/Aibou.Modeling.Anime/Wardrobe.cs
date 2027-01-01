// Rest landmarks and layered fitting adapted from Anime Pilot models/rig.ts and wrap.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;
using static Aibou.Modeling.Anime.HeadShape;

namespace Aibou.Modeling.Anime;

/// <summary>Measured clothing and attachments. Each part can be built and cached independently against the same rig.</summary>
public sealed partial class Wardrobe(DressForm form, Rig rig, PartCache quality)
{
    private readonly DressForm body = form;
    private readonly Rig bones = rig;
    private readonly List<AibouMesh> pieces = [];
    private enum Mount { Trunk, Coat, Lapel, Arm, Leg, Hip, Thigh, Shoulder, Hand }
    private int Steps(int count) => quality.Steps(count);

    /// <summary>Collect the fitted surfaces without changing their skin weights.</summary>
    public AibouMesh Finish(string name) => Join(name, [.. pieces]);

    private void Add(AibouMesh mesh, int rgb, Mount mount, int side = 1, AnimeKind kind = AnimeKind.Cloth,
        float ink = .55f, float open = .58f, Action<AibouVertex[], int>? detail = null)
    {
        string prefix = side > 0 ? "Left" : "Right";
        Vector4 paint = new(FaceDrawing.Linear(rgb), ink);
        int hip = bones["Hips"], spine = bones["Spine"], chest = bones["Chest"], bust = bones["UpperChest"];
        int upper = bones[prefix + "UpperArm"], lower = bones[prefix + "LowerArm"], hand = bones[prefix + "Hand"];
        int thigh = bones[prefix + "UpperLeg"], shin = bones[prefix + "LowerLeg"], foot = bones[prefix + "Foot"];
        int neck = bones["Neck"], coat = bones["CoatSwing"], toes = bones[prefix + "Toes"];
        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            ref AibouVertex v = ref mesh.Vertices[i];
            v.Color = paint;
            v.TexCoord1 = new((float)kind, open);
            Vector3 p = v.Position;
            float y = p.Y;
            (int a, int b, float t) = mount switch
            {
                Mount.Shoulder => (upper, upper, 0f),
                Mount.Lapel => (bust, upper, Smooth(body.Shoulder.X, body.Shoulder.X + .092f, Math.Abs(p.X)) * .77f),
                Mount.Hip => (hip, hip, 0f),
                Mount.Thigh => (thigh, thigh, 0f),
                Mount.Hand => (hand, hand, 0f),
                Mount.Arm when y < body.Wrist.Y + .045f => (lower, hand, Smooth(body.Wrist.Y + .035f, body.Wrist.Y - .03f, y)),
                Mount.Arm when y > body.Shoulder.Y - .05f => (upper, bust, Smooth(body.Shoulder.X, body.Shoulder.X * .56f, Math.Abs(p.X))),
                Mount.Arm => (upper, lower, Smooth(body.Elbow.Y + .065f, body.Elbow.Y - .065f, y)),
                Mount.Leg when y < body.Ankle.Y => (foot, toes, Smooth(body.Toe.Z - .025f, body.Toe.Z + .035f, p.Z)),
                Mount.Leg when y < body.Ankle.Y + .08f => (foot, shin, Smooth(body.Ankle.Y, body.Ankle.Y + .065f, y)),
                Mount.Leg when y > body.Hip.Y - .09f => (thigh, hip, Smooth(body.Hip.Y - .09f, body.Hip.Y + .025f, y)),
                Mount.Leg => (thigh, shin, Smooth(body.Knee.Y + .065f, body.Knee.Y - .065f, y)),
                Mount.Coat when y < body.Hips.Y => (hip, coat, Smooth(body.Hips.Y, body.Knee.Y, y)),
                _ when y < body.Waist.Y => (hip, spine, Smooth(body.Hips.Y, body.Waist.Y, y)),
                _ when y < body.Chest.Y => (spine, chest, Smooth(body.Waist.Y, body.Chest.Y, y)),
                _ when y < body.Bust.Y => (chest, bust, Smooth(body.Chest.Y, body.Bust.Y, y)),
                _ => (bust, neck, Smooth(body.Neck.Y - .04f, body.Neck.Y + .045f, y))
            };
            v.BoneIndex0 = (uint)a;
            v.BoneIndex1 = (uint)b;
            v.BoneWeights = new(1 - t, t, 0, 0);
            detail?.Invoke(mesh.Vertices, i);
        }
        pieces.Add(mesh);
    }

    private void Piping(Vector3[] path, float radius, int rgb, Mount mount, int s = 1, float ink = .18f) =>
        Add(Tube(path, Steps(Math.Max(3, path.Length * 2)), Steps(7), _ => radius), rgb, mount, s, ink: ink);

    private static Vector3[] Path(int count, Func<double, Vector3> at) =>
        [.. Enumerable.Range(0, count + 1).Select(i => at((double)i / count))];

    private void Panel(double low, double high, int rows, Func<double, double, Vector3> at, int rgb,
        Mount mount, int s = 1, AnimeKind kind = AnimeKind.Cloth, float ink = .52f, int columns = 36,
        Action<AibouVertex[], int>? detail = null) =>
        Add(Grid(Steps(columns), Steps(rows), (u, v) => at(u * Math.Tau, double.Lerp(low, high, v)),
            wrap: true, flip: s < 0), rgb, mount, s, kind, ink, detail: detail);
}

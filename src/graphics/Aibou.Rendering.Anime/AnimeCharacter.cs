using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Modeling;

namespace Aibou.Rendering.Anime;

/// <summary>A single skinned draw with baked view morphs and a fixed pair of expression layers.</summary>
public sealed record AnimeCharacter(AibouMesh Mesh, AibouSkeleton Skeleton, AibouTexture Atlas,
    Vector4 Landmarks, Vector3 SkinShade, Vector3 ClothShade)
{
    /// <summary>Compiles rest parts once. The signed profiles and delayed far cheek are applied before skinning.</summary>
    public static AnimeCharacter Build(string name, AibouMesh body, AibouMesh head, AibouMesh hair,
        HeadShape shape, HairStyle style, FaceDrawing drawing, Vector3 spine, Vector3 neck,
        Vector3 skinShade, Vector3 clothShade, int atlasWidth = 1280)
    {
        Rig rig = new();
        int root = rig.Add("Spine", spine);
        int collar = rig.Add("Neck", neck, root);
        int skull = rig.Add("Head", shape.Pivot, collar);
        shape.ShadeFringe(head, hair);
        AibouMesh mesh = Forms.Join(name, body, head, hair);
        AibouMorphTarget Target(string label) => new() { Name = label, PositionDeltas = new Vector3[mesh.Vertices.Length] };
        AibouMorphTarget[] targets = [Target("Left"), Target("Right"), Target("FarLeft"), Target("FarRight"), Target("Profile")];
        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            ref AibouVertex v = ref mesh.Vertices[i];
            Vector3 p = v.Position;
            if (i < body.Vertices.Length)
            {
                float blend = HeadShape.Smooth(neck.Y - .024f, shape.Pivot.Y, p.Y);
                rig.Bind(ref v, (root, 1 - blend), (collar, blend));
                continue;
            }
            rig.Bind(ref v, (skull, 1));
            bool face = v.TexCoord1.X == (float)AnimeKind.Face;
            if (face)
            {
                targets[4].PositionDeltas[i].Z = shape.ProfileOffset(p);
            }
            for (int j = 0; j < 2; j++)
            {
                float sign = 2 * j - 1;
                bool far = face && p.X * sign < 0;
                Vector3 turned = face ? shape.Turn(v) : style.Turn(v, sign);
                targets[far ? j + 2 : j].PositionDeltas[i] = turned - p;
            }
        }
        AibouMesh skinned = new()
        {
            Name = name, Bounds = mesh.Bounds, Vertices = mesh.Vertices, Indices = mesh.Indices,
            Lods = mesh.Lods, MorphTargets = targets, HeadBoneIndex = skull
        };
        Vector2 eye = drawing.UV(drawing.Eye);
        Vector4 landmarks = new(-drawing.Origin.X / drawing.Extent.X, drawing.Eye.X / drawing.Extent.X,
            eye.Y, drawing.UV(drawing.Mouth[0]).Y);
        return new(skinned, rig.Skeleton(name, skull), drawing.Atlas(atlasWidth), landmarks, skinShade, clothShade);
    }

    /// <summary>Compute a compact pose from the camera direction in head-local space.</summary>
    public static Vector4 Pose(Vector3 direction, float blink, float smile)
    {
        float yaw = MathF.Atan2(direction.X, direction.Z) * 180 / MathF.PI;
        float angle = Math.Abs(yaw);
        float side = Math.Sign(yaw) * HeadShape.Smooth(18, 90, angle) * (1 - HeadShape.Smooth(116, 168, angle));
        float slant = Math.Clamp(direction.X / Math.Max(.45f, direction.Z), -1.2f, 1.2f);
        return new(side, slant, Math.Clamp(blink, 0, 1), Math.Clamp(smile, 0, 1));
    }

    /// <summary>Target weights ordered as left, right, delayed left and delayed right.</summary>
    public static Vector4 Weights(float side)
    {
        float left = Math.Max(0, -side);
        float right = Math.Max(0, side);
        float delayed = HeadShape.Smooth(.86f, 1, Math.Abs(side));
        return new(left, right, left * delayed, right * delayed);
    }

    /// <summary>The drawn nose becomes a modeled silhouette near profile.</summary>
    public static float ProfileWeight(float side) => HeadShape.Smooth(.61f, .88f, Math.Abs(side));
}

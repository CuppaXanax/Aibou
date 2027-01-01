using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Compile measured parts into runtime assets.</summary>
public static class CharacterBuilder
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

}

using System.Numerics;
using Aibou.Animation.Spring;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Compile measured parts into runtime assets.</summary>
public static class CharacterBuilder
{
    /// <summary>Compiles rest parts once. The signed profiles and delayed far cheek are applied before skinning.</summary>
    public static AnimeCharacter Build(string name, AibouMesh body, AibouMesh head, AibouMesh hair,
        HeadShape shape, HairStyle style, FaceDrawing drawing, DressForm form,
        Vector3 skinShade, Vector3 clothShade, int atlasWidth = 1280, bool levels = true)
    {
        Rig rig = form.Skeleton(shape.Pivot);
        int skull = rig["Head"];
        int swing = rig["HairSwing"];
        shape.ShadeFringe(head, hair);
        AibouMesh mesh = Forms.Join(name, body, head, hair);
        AibouMorphTarget Target(string label) => new() { Name = label, PositionDeltas = new Vector3[mesh.Vertices.Length] };
        AibouMorphTarget[] targets = [Target("Left"), Target("Right"), Target("FarLeft"), Target("FarRight"), Target("Profile"), Target("Quarter")];
        for (int i = body.Vertices.Length; i < mesh.Vertices.Length; i++)
        {
            ref AibouVertex v = ref mesh.Vertices[i];
            Vector3 p = v.Position;
            float free = i >= body.Vertices.Length + head.Vertices.Length
                ? HeadShape.Smooth(shape.Pivot.Y, form.Bust.Y, p.Y) * (p.Z < 0 ? 1 : .26f) : 0;
            rig.Bind(ref v, (skull, 1 - free), (swing, free));
            bool face = v.TexCoord1.X == (float)AnimeKind.Face;
            if (face)
            {
                targets[4].PositionDeltas[i].Z = shape.ProfileOffset(p);
                float outer = HeadShape.Smooth(shape.EarCenter.X * .83f, shape.EarCenter.X, Math.Abs(p.X) / shape.Scale);
                float level = (p.Y - shape.Pivot.Y) / shape.Scale + shape.Pivot.Y - shape.Lift;
                targets[5].PositionDeltas[i].X = Math.Sign(p.X) * style.QuarterEase * 1.58f * outer *
                    HeadShape.Smooth(shape.EarRadii.Y * 1.4f, shape.EarRadii.Y * .85f, Math.Abs(level - shape.EarCenter.Y));
            }
            else if (v.TexCoord1.X == (float)AnimeKind.Hair)
            {
                targets[5].PositionDeltas[i].X = Math.Sign(p.X) * style.QuarterEase *
                    HeadShape.Smooth(.045f, .093f, Math.Abs(p.X)) * HeadShape.Smooth(form.Bust.Y, shape.Pivot.Y, p.Y);
            }
            for (int j = 0; j < 2; j++)
            {
                float sign = 2 * j - 1;
                bool far = face && p.X * sign < 0;
                Vector3 turned = face ? shape.Turn(v) : style.Turn(v, sign);
                targets[far ? j + 2 : j].PositionDeltas[i] = turned - p;
            }
        }
        AibouMesh skinned = levels && mesh.Lods.Length == 1 ? GeometryPreprocessor.BuildLodsAndMeshlets(name, mesh.Vertices, mesh.Indices, targets) : new()
        {
            Name = name, Bounds = mesh.Bounds, Vertices = mesh.Vertices, Indices = mesh.Indices,
            Lods = mesh.Lods, MorphTargets = targets
        };
        skinned.HeadBoneIndex = skull;
        Vector2 eye = drawing.UV(drawing.Eye);
        Vector4 landmarks = new(-drawing.Origin.X / drawing.Extent.X, drawing.Eye.X / drawing.Extent.X,
            eye.Y, drawing.UV(drawing.Mouth[0]).Y);
        var skeleton = rig.Skeleton(name, skull);
        SpringBoneJointConfig Swing(int id, float stiffness) => new()
        {
            JointIndex = id, BoneLength = skeleton.Joints[id + 1].RestLocalTransform.Position.Length(),
            Stiffness = stiffness, Drag = .21f, GravityPower = .25f
        };
        return new(skinned, skeleton, drawing.Atlas(atlasWidth), landmarks, skinShade, clothShade)
        {
            Springs = [Swing(swing, 230), Swing(rig["CoatSwing"], 145)]
        };
    }
}

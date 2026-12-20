using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.IntegrationTests;

/// <summary>
/// A procedural, rights-clear anime head for NPR golden tests: an egg-shaped face, a hair cap with a fringe line, five
/// bang clumps, eyes, and a mouth, all skinned to a <c>head</c> joint under a <c>neck</c> root so a pose change turns the
/// whole head. Every part is analytic, so no third-party asset is needed to reproduce the goldens.
/// </summary>
internal static class NprGoldenFixture
{
    public const int HeadJoint = 1;
    public static readonly Vector3 NeckWorld = new(0f, 1.45f, 0f);
    public static readonly Vector3 HeadLocal = new(0f, 0.10f, 0f);
    public static readonly Vector3 FaceCenter = new(0f, 1.60f, 0f);
    private static readonly Vector3 FaceRadii = new(0.080f, 0.098f, 0.086f);
    private static readonly Vector3 HairCenter = FaceCenter + new Vector3(0f, 0.010f, -0.004f);
    private static readonly Vector3 HairRadii = new(0.090f, 0.106f, 0.096f);

    public static AibouSkeleton CreateSkeleton()
    {
        Vector3 headWorld = NeckWorld + HeadLocal;
        return new AibouSkeleton
        {
            Name = "NprGoldenHead",
            HeadBoneIndex = HeadJoint,
            Joints =
            [
                new SkeletonJoint
                {
                    Name = "neck",
                    HumanoidBoneName = "neck",
                    InverseBindMatrix = Matrix4x4.CreateTranslation(-NeckWorld),
                    RestLocalTransform = new Transform(NeckWorld, Quaternion.Identity, Vector3.One)
                },
                new SkeletonJoint
                {
                    Name = "head",
                    ParentIndex = 0,
                    HumanoidBoneName = "head",
                    InverseBindMatrix = Matrix4x4.CreateTranslation(-headWorld),
                    RestLocalTransform = new Transform(HeadLocal, Quaternion.Identity, Vector3.One)
                }
            ]
        };
    }

    /// <summary>Returns the head's local transform turned by <paramref name="yaw"/> and tilted by <paramref name="pitch"/>.</summary>
    public static Transform HeadPose(float yaw, float pitch) =>
        new(HeadLocal, Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0f), Vector3.One);

    public static AibouMesh CreateFace() => Build("Face", Ellipsoid(FaceCenter, FaceRadii, Quaternion.Identity, 28, 40, _ => MathF.PI));

    public static AibouMesh CreateHair()
    {
        // The cap reaches the brow at the front (phi = 0 faces the camera) and the nape at the back.
        var parts = new List<(AibouVertex[] Vertices, uint[] Indices)>
        {
            Ellipsoid(HairCenter, HairRadii, Quaternion.Identity, 22, 48,
                phi => float.Lerp(0.33f * MathF.PI, 0.80f * MathF.PI, (1f - MathF.Cos(phi)) * 0.5f))
        };
        for (int i = -2; i <= 2; i++)
        {
            float phi = i * 0.26f;
            Vector3 onCap = HairCenter + (Direction(0.36f * MathF.PI, phi) * HairRadii);
            Quaternion fan = Quaternion.CreateFromYawPitchRoll(phi, -0.35f, -phi * 0.55f);
            Vector3 center = onCap + Vector3.Transform(new Vector3(0f, -0.030f, 0.004f), fan);
            parts.Add(Ellipsoid(center, new Vector3(0.017f, 0.040f, 0.009f), fan, 10, 14, _ => MathF.PI));
        }

        return Build("Hair", Merge(parts));
    }

    public static AibouMesh CreateEyes()
    {
        var parts = new List<(AibouVertex[] Vertices, uint[] Indices)>();
        foreach (float phi in new[] { -0.36f, 0.36f })
        {
            Vector3 surface = FaceCenter + (Direction(0.55f * MathF.PI, phi) * FaceRadii);
            parts.Add(Ellipsoid(surface, new Vector3(0.012f, 0.018f, 0.004f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, phi), 8, 14, _ => MathF.PI));
        }

        Vector3 mouth = FaceCenter + (Direction(0.72f * MathF.PI, 0f) * FaceRadii);
        parts.Add(Ellipsoid(mouth, new Vector3(0.011f, 0.003f, 0.003f), Quaternion.Identity, 6, 12, _ => MathF.PI));
        return Build("Eyes", Merge(parts));
    }

    /// <summary>Creates an MToon material with flat cel lighting and an optional pixel-floored outline.</summary>
    public static AibouMaterial CreateMaterial(string name, Vector3 baseColor, Vector3 shadeColor, float outlineWidth, float outlineMinPixels, Vector3 ink)
    {
        var material = new AibouMaterial { Name = name, ShadingModel = MaterialShadingModel.MToon, ShaderTemplate = "Aibou/MToon" };
        material.SetVector(MaterialParameterNames.BaseColor, new Vector4(baseColor, 1f));
        material.SetVector(MaterialParameterNames.ShadeColor, new Vector4(shadeColor, 1f));
        material.SetVector(MaterialParameterNames.RimColor, new Vector4(0.10f, 0.11f, 0.16f, 1f));
        material.SetVector(MaterialParameterNames.OutlineColor, new Vector4(ink, 1f));
        material.SetScalar(MaterialParameterNames.ShadeShift, 0f);
        material.SetScalar(MaterialParameterNames.Toony, 0.95f);
        material.SetScalar(MaterialParameterNames.RimPower, 4f);
        material.SetScalar(MaterialParameterNames.OutlineWidth, outlineWidth);
        material.SetScalar(MaterialParameterNames.OutlineMinPixelWidth, outlineMinPixels);
        return material;
    }

    private static Vector3 Direction(float theta, float phi)
    {
        (float sinTheta, float cosTheta) = MathF.SinCos(theta);
        (float sinPhi, float cosPhi) = MathF.SinCos(phi);
        return new Vector3(sinTheta * sinPhi, cosTheta, sinTheta * cosPhi);
    }

    private static (AibouVertex[] Vertices, uint[] Indices) Ellipsoid(
        Vector3 center, Vector3 radii, Quaternion rotation, int rings, int segments, Func<float, float> maxTheta)
    {
        var vertices = new AibouVertex[(rings + 1) * (segments + 1)];
        for (int s = 0; s <= segments; s++)
        {
            float phi = (MathF.Tau * s / segments) - MathF.PI;
            float thetaEnd = maxTheta(phi);
            for (int r = 0; r <= rings; r++)
            {
                Vector3 unit = Direction(thetaEnd * r / rings, phi);
                Vector3 local = unit * radii;
                Vector3 normal = Vector3.Normalize(unit / radii);
                vertices[(s * (rings + 1)) + r] = new AibouVertex
                {
                    Position = center + Vector3.Transform(local, rotation),
                    Normal = Vector3.Transform(normal, rotation),
                    TexCoord = new Vector2((float)s / segments, (float)r / rings),
                    Tangent = new Vector4(Vector3.Transform(new Vector3(MathF.Cos(phi), 0f, -MathF.Sin(phi)), rotation), 1f),
                    BoneIndex0 = HeadJoint,
                    BoneWeights = Vector4.UnitX,
                    Color = Vector4.One
                };
            }
        }

        var indices = new List<uint>(rings * segments * 6);
        for (int s = 0; s < segments; s++)
        {
            for (int r = 0; r < rings; r++)
            {
                uint a = (uint)((s * (rings + 1)) + r);
                uint b = (uint)(((s + 1) * (rings + 1)) + r);
                AddOutward(vertices, indices, a, b, a + 1);
                AddOutward(vertices, indices, b, b + 1, a + 1);
            }
        }

        return (vertices, indices.ToArray());
    }

    private static void AddOutward(AibouVertex[] vertices, List<uint> indices, uint a, uint b, uint c)
    {
        Vector3 pa = vertices[a].Position, pb = vertices[b].Position, pc = vertices[c].Position;
        Vector3 face = Vector3.Cross(pb - pa, pc - pa);
        if (face.LengthSquared() < 1e-14f)
        {
            return;
        }

        Vector3 normal = vertices[a].Normal + vertices[b].Normal + vertices[c].Normal;
        if (Vector3.Dot(face, normal) >= 0f)
        {
            indices.Add(a);
            indices.Add(b);
            indices.Add(c);
        }
        else
        {
            indices.Add(a);
            indices.Add(c);
            indices.Add(b);
        }
    }

    private static (AibouVertex[] Vertices, uint[] Indices) Merge(List<(AibouVertex[] Vertices, uint[] Indices)> parts)
    {
        var vertices = new List<AibouVertex>();
        var indices = new List<uint>();
        foreach (var (partVertices, partIndices) in parts)
        {
            uint baseVertex = (uint)vertices.Count;
            vertices.AddRange(partVertices);
            foreach (uint index in partIndices)
            {
                indices.Add(baseVertex + index);
            }
        }

        return (vertices.ToArray(), indices.ToArray());
    }

    private static AibouMesh Build(string name, (AibouVertex[] Vertices, uint[] Indices) geometry)
    {
        var bounds = BoundingBox.Empty;
        foreach (AibouVertex vertex in geometry.Vertices)
        {
            bounds.Encapsulate(vertex.Position);
        }

        return new AibouMesh
        {
            Name = name,
            Vertices = geometry.Vertices,
            Indices = geometry.Indices,
            Bounds = new BoundingBox(bounds.Min - new Vector3(0.05f), bounds.Max + new Vector3(0.05f)),
            HeadBoneIndex = HeadJoint
        };
    }
}

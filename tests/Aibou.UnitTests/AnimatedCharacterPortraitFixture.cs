using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;

namespace Aibou.UnitTests;

/// <summary>
/// Procedural, rights-clear animated morphing character portrait fixture (skin head with morph targets,
/// anatomical eyes, hybrid strands+cards groom, and fabric collar) shared across physical close-up,
/// stylized VRM/MToon, backlight, outdoor, and offline Reference tests with zero engine edits.
/// </summary>
internal sealed class AnimatedCharacterPortraitFixture : IDeformationProvider
{
    public const int NeckBoneIndex = 0;
    public const int HeadBoneIndex = 1;

    private readonly Matrix4x4[] _currentBones = [Matrix4x4.Identity, Matrix4x4.Identity];
    private readonly Matrix4x4[] _previousBones = [Matrix4x4.Identity, Matrix4x4.Identity];
    private readonly float[] _currentMorphs = [0f, 0f];
    private readonly float[] _previousMorphs = [0f, 0f];
    private readonly DeformationHandle _deformationHandle = new(1);
    private ulong _poseVersion = 1;

    public AibouMesh HeadMesh { get; }
    public AibouMesh EyeMesh { get; }
    public AibouGroom GroomAsset { get; }
    public AibouMesh HairMesh { get; }
    public AibouMesh CollarMesh { get; }

    public AibouMaterial PhysicalSkinMaterial { get; }
    public AibouMaterial PhysicalEyeMaterial { get; }
    public AibouMaterial PhysicalHairMaterial { get; }
    public AibouMaterial PhysicalFabricMaterial { get; }
    public AibouMaterial StylizedMToonSkinMaterial { get; }

    public AssetHandle<AibouMesh> HeadMeshHandle { get; private set; }
    public AssetHandle<AibouMesh> EyeMeshHandle { get; private set; }
    public AssetHandle<AibouMesh> HairMeshHandle { get; private set; }
    public AssetHandle<AibouMesh> CollarMeshHandle { get; private set; }

    public AssetHandle<AibouMaterial> SkinMaterialHandle { get; private set; }
    public AssetHandle<AibouMaterial> EyeMaterialHandle { get; private set; }
    public AssetHandle<AibouMaterial> HairMaterialHandle { get; private set; }
    public AssetHandle<AibouMaterial> FabricMaterialHandle { get; private set; }
    public AssetHandle<AibouMaterial> StylizedSkinMaterialHandle { get; private set; }

    public uint HeadInstanceId { get; private set; }
    public uint EyeInstanceId { get; private set; }
    public uint HairInstanceId { get; private set; }
    public uint CollarInstanceId { get; private set; }

    public DeformationHandle DeformationHandle => _deformationHandle;

    public AnimatedCharacterPortraitFixture()
    {
        HeadMesh = BuildMorphedHeadMesh();
        EyeMesh = BuildEyeMesh();
        GroomAsset = BuildHybridGroom();
        HairMesh = GroomMeshBuilder.BuildMesh(GroomAsset);
        CollarMesh = BuildFabricCollarMesh();

        PhysicalSkinMaterial = CreatePhysicalSkinMaterial();
        PhysicalEyeMaterial = CreatePhysicalEyeMaterial();
        PhysicalHairMaterial = CreatePhysicalHairMaterial();
        PhysicalFabricMaterial = CreatePhysicalFabricMaterial();
        StylizedMToonSkinMaterial = CreateStylizedMToonSkinMaterial();
    }

    public void RegisterAndPopulate(ContentManager content, RenderScene scene, bool stylized = false)
    {
        HeadMeshHandle = content.RegisterMesh(HeadMesh);
        EyeMeshHandle = content.RegisterMesh(EyeMesh);
        HairMeshHandle = content.RegisterMesh(HairMesh);
        CollarMeshHandle = content.RegisterMesh(CollarMesh);

        SkinMaterialHandle = content.RegisterMaterial(PhysicalSkinMaterial);
        EyeMaterialHandle = content.RegisterMaterial(PhysicalEyeMaterial);
        HairMaterialHandle = content.RegisterMaterial(PhysicalHairMaterial);
        FabricMaterialHandle = content.RegisterMaterial(PhysicalFabricMaterial);
        StylizedSkinMaterialHandle = content.RegisterMaterial(StylizedMToonSkinMaterial);

        Matrix4x4 identity = Matrix4x4.Identity;
        HeadInstanceId = scene.AddInstance(
            HeadMeshHandle,
            stylized ? StylizedSkinMaterialHandle : SkinMaterialHandle,
            in identity,
            _deformationHandle);
        EyeInstanceId = scene.AddInstance(EyeMeshHandle, EyeMaterialHandle, in identity, _deformationHandle);
        HairInstanceId = scene.AddInstance(HairMeshHandle, HairMaterialHandle, in identity, _deformationHandle);
        CollarInstanceId = scene.AddInstance(CollarMeshHandle, FabricMaterialHandle, in identity, _deformationHandle);
    }

    public void AdvancePose(float headYawRadians, float headPitchRadians, float jawOpenWeight, float smileWeight)
    {
        Array.Copy(_currentBones, _previousBones, _currentBones.Length);
        Array.Copy(_currentMorphs, _previousMorphs, _currentMorphs.Length);

        Vector3 headPivot = new(0f, 1.55f, 0f);
        Matrix4x4 rot = Matrix4x4.CreateFromYawPitchRoll(headYawRadians, headPitchRadians, 0f);
        _currentBones[NeckBoneIndex] = Matrix4x4.Identity;
        _currentBones[HeadBoneIndex] =
            Matrix4x4.CreateTranslation(-headPivot) * rot * Matrix4x4.CreateTranslation(headPivot);

        _currentMorphs[0] = Math.Clamp(jawOpenWeight, 0f, 1f);
        _currentMorphs[1] = Math.Clamp(smileWeight, 0f, 1f);
        _poseVersion++;
    }

    public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
    {
        if (handle != _deformationHandle)
        {
            data = default;
            return false;
        }

        data = new DeformationFrameData(
            _currentBones,
            _previousBones,
            _currentMorphs,
            _previousMorphs,
            new BoundingSphere(new Vector3(0f, 1.60f, 0f), 0.35f),
            _poseVersion);
        return true;
    }

    private static AibouMaterial CreatePhysicalSkinMaterial()
    {
        var material = new AibouMaterial
        {
            Name = "PortraitSkinPhysical",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.76f, 0.56f, 0.45f, 1f) },
            Scalars =
            {
                [MaterialParameterNames.Roughness] = 0.42f,
                [MaterialParameterNames.Metallic] = 0f
            }
        };
        SkinDiffusionProfile.FromPreset(SkinDiffusionPreset.Caucasian).ApplyTo(material);
        new CharacterLightControls
        {
            RimColor = new Vector3(1f, 0.92f, 0.85f),
            RimBoost = 0.25f,
            BacklightBoost = 0.35f,
            IndirectScale = 0.95f,
            ShadowTint = new Vector3(0.95f, 0.82f, 0.78f),
            ShadowTintWeight = 0.2f
        }.ApplyTo(material);
        return material;
    }

    private static AibouMaterial CreatePhysicalEyeMaterial()
    {
        var material = new AibouMaterial
        {
            Name = "PortraitEyePhysical",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.18f, 0.38f, 0.62f, 1f) },
            Scalars =
            {
                [MaterialParameterNames.Roughness] = 0.06f,
                [MaterialParameterNames.Metallic] = 0f
            }
        };
        EyeOpticsProfile.Default.ApplyTo(material);
        return material;
    }

    private static AibouMaterial CreatePhysicalHairMaterial()
    {
        var material = new AibouMaterial
        {
            Name = "PortraitHairPhysical",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.16f, 0.11f, 0.08f, 1f) },
            Scalars =
            {
                [MaterialParameterNames.Roughness] = 0.32f,
                [MaterialParameterNames.Metallic] = 0f
            }
        };
        HairFiberProfile.Default.ApplyTo(material);
        return material;
    }

    private static AibouMaterial CreatePhysicalFabricMaterial()
    {
        var material = new AibouMaterial
        {
            Name = "PortraitCollarFabric",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.22f, 0.10f, 0.16f, 1f) },
            Scalars =
            {
                [MaterialParameterNames.Roughness] = 0.78f,
                [MaterialParameterNames.Metallic] = 0f
            }
        };
        FabricMaterialProfile.Default.ApplyTo(material);
        return material;
    }

    private static AibouMaterial CreateStylizedMToonSkinMaterial()
    {
        return new AibouMaterial
        {
            Name = "PortraitSkinStylizedMToon",
            ShadingModel = MaterialShadingModel.MToon,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.80f, 0.72f, 1f),
                [MaterialParameterNames.ShadeColor] = new Vector4(0.74f, 0.50f, 0.48f, 1f)
            },
            Scalars =
            {
                [MaterialParameterNames.ShadeShift] = -0.05f,
                [MaterialParameterNames.Toony] = 0.85f,
                [MaterialParameterNames.OutlineWidth] = 0.002f
            }
        };
    }

    private static AibouMesh BuildMorphedHeadMesh()
    {
        (AibouVertex[] vertices, uint[] indices) = BuildUvSphere(
            center: new Vector3(0f, 1.60f, 0f),
            radii: new Vector3(0.085f, 0.105f, 0.092f),
            rings: 12,
            segments: 16,
            boneIndex: HeadBoneIndex);

        var jawDeltas = new Vector3[vertices.Length];
        var jawNormals = new Vector3[vertices.Length];
        var smileDeltas = new Vector3[vertices.Length];
        var smileNormals = new Vector3[vertices.Length];

        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = vertices[i].Position;
            if (p.Y < 1.56f && p.Z > 0f)
            {
                jawDeltas[i] = new Vector3(0f, -0.018f, 0.004f);
                jawNormals[i] = new Vector3(0f, -0.05f, 0.02f);
            }
            if (MathF.Abs(p.X) > 0.02f && p.Y is > 1.53f and < 1.59f && p.Z > 0.02f)
            {
                smileDeltas[i] = new Vector3(MathF.Sign(p.X) * 0.006f, 0.009f, 0.003f);
                smileNormals[i] = new Vector3(0f, 0.04f, 0.02f);
            }
        }

        return new AibouMesh
        {
            Name = "PortraitHead",
            Vertices = vertices,
            Indices = indices,
            MorphTargets =
            [
                new AibouMorphTarget { Name = "jawOpen", PositionDeltas = jawDeltas, NormalDeltas = jawNormals },
                new AibouMorphTarget { Name = "smile", PositionDeltas = smileDeltas, NormalDeltas = smileNormals }
            ]
        };
    }

    private static AibouMesh BuildEyeMesh()
    {
        (AibouVertex[] vertices, uint[] indices) = BuildUvSphere(
            center: new Vector3(-0.030f, 1.615f, 0.075f),
            radii: new Vector3(0.013f, 0.013f, 0.013f),
            rings: 8,
            segments: 12,
            boneIndex: HeadBoneIndex);
        return new AibouMesh
        {
            Name = "PortraitEyeLeft",
            Vertices = vertices,
            Indices = indices
        };
    }

    private static AibouMesh BuildFabricCollarMesh()
    {
        (AibouVertex[] vertices, uint[] indices) = BuildUvSphere(
            center: new Vector3(0f, 1.44f, 0f),
            radii: new Vector3(0.095f, 0.035f, 0.085f),
            rings: 6,
            segments: 12,
            boneIndex: NeckBoneIndex);
        return new AibouMesh
        {
            Name = "PortraitCollar",
            Vertices = vertices,
            Indices = indices
        };
    }

    private static AibouGroom BuildHybridGroom()
    {
        var strands = new List<GroomStrand>();
        for (int i = 0; i < 12; i++)
        {
            float angle = -1.1f + (2.2f * i / 11f);
            Vector3 root = new(MathF.Sin(angle) * 0.075f, 1.69f, MathF.Cos(angle) * 0.072f);
            strands.Add(new GroomStrand
            {
                ClumpId = i / 3,
                BoneIndex = HeadBoneIndex,
                RootWidth = 0.0028f,
                TipWidth = 0.0007f,
                SelfShadowOpacity = 0.85f,
                ControlPoints =
                [
                    root,
                    root + new Vector3(MathF.Sin(angle) * 0.012f, -0.025f, MathF.Cos(angle) * 0.010f),
                    root + new Vector3(MathF.Sin(angle) * 0.016f, -0.060f, MathF.Cos(angle) * 0.012f),
                    root + new Vector3(MathF.Sin(angle) * 0.014f, -0.095f, MathF.Cos(angle) * 0.008f)
                ]
            });
        }

        var cards = new List<GroomCard>();
        for (int c = 0; c < 4; c++)
        {
            float angle = -0.9f + (1.8f * c / 3f);
            Vector3 root = new(MathF.Sin(angle) * 0.082f, 1.685f, MathF.Cos(angle) * 0.078f);
            Vector3 normal = Vector3.Normalize(new Vector3(MathF.Sin(angle), 0.15f, MathF.Cos(angle)));
            cards.Add(new GroomCard
            {
                ClumpId = c,
                BoneIndex = HeadBoneIndex,
                HalfWidth = 0.016f,
                SelfShadowOpacity = 0.9f,
                CenterLine =
                [
                    root,
                    root + new Vector3(0f, -0.045f, 0.004f),
                    root + new Vector3(0f, -0.090f, 0.002f)
                ],
                Normals = [normal, normal, normal]
            });
        }

        return new AibouGroom
        {
            Name = "PortraitHairHybrid",
            Representation = GroomRepresentation.Hybrid,
            HeadBoneIndex = HeadBoneIndex,
            SelfShadowDensity = 0.8f,
            Strands = strands.ToArray(),
            Cards = cards.ToArray(),
            Lods = AibouGroom.CreateDefaultLods(GroomRepresentation.Hybrid)
        };
    }

    private static (AibouVertex[] Vertices, uint[] Indices) BuildUvSphere(
        Vector3 center,
        Vector3 radii,
        int rings,
        int segments,
        uint boneIndex)
    {
        var vertices = new List<AibouVertex>((rings + 1) * (segments + 1));
        var indices = new List<uint>(rings * segments * 6);

        for (int r = 0; r <= rings; r++)
        {
            float v = (float)r / rings;
            float theta = v * MathF.PI;
            float sinTheta = MathF.Sin(theta);
            float cosTheta = MathF.Cos(theta);

            for (int s = 0; s <= segments; s++)
            {
                float u = (float)s / segments;
                float phi = u * MathF.Tau;
                float sinPhi = MathF.Sin(phi);
                float cosPhi = MathF.Cos(phi);

                Vector3 unit = new(sinTheta * sinPhi, cosTheta, sinTheta * cosPhi);
                Vector3 position = center + (unit * radii);
                Vector3 normal = Vector3.Normalize(unit / radii);
                Vector3 tangent = Vector3.Normalize(new Vector3(cosPhi, 0f, -sinPhi));

                vertices.Add(new AibouVertex
                {
                    Position = position,
                    Normal = normal,
                    Tangent = new Vector4(tangent, 1f),
                    TexCoord = new Vector2(u, v),
                    Color = Vector4.One,
                    BoneIndex0 = boneIndex,
                    BoneWeights = new Vector4(1f, 0f, 0f, 0f)
                });
            }
        }

        int stride = segments + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < segments; s++)
            {
                uint i0 = (uint)(r * stride + s);
                uint i1 = (uint)(r * stride + s + 1);
                uint i2 = (uint)((r + 1) * stride + s);
                uint i3 = (uint)((r + 1) * stride + s + 1);

                indices.Add(i0);
                indices.Add(i2);
                indices.Add(i1);
                indices.Add(i1);
                indices.Add(i2);
                indices.Add(i3);
            }
        }

        return (vertices.ToArray(), indices.ToArray());
    }
}

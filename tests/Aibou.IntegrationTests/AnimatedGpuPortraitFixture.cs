using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;

namespace Aibou.IntegrationTests;

/// <summary>
/// Procedural, rights-clear animated morphing character portrait fixture for native D3D12/Vulkan GPU tests:
/// morphed skinned head (skin diffusion + dual lobes + character light controls), anatomical left/right eyes
/// (cornea optics), hybrid strands+cards groom (hair fiber scattering), fabric collar, and shadow backdrop.
/// </summary>
internal sealed class AnimatedGpuPortraitFixture : IDeformationProvider
{
    private const int NeckBoneIndex = 0;
    private const int HeadBoneIndex = 1;
    private static readonly Vector3 HeadPivot = new(0f, 1.55f, 0f);
    private static readonly Vector3 HeadCenter = new(0f, 1.62f, 0f);

    private readonly Matrix4x4[] _currentBones = [Matrix4x4.Identity, Matrix4x4.Identity];
    private readonly Matrix4x4[] _previousBones = [Matrix4x4.Identity, Matrix4x4.Identity];
    private readonly float[] _currentMorphs = [0f, 0f];
    private readonly float[] _previousMorphs = [0f, 0f];
    private readonly DeformationHandle _deformationHandle = new(1);
    private ulong _poseVersion = 1;

    public uint HeadInstanceId { get; private set; }
    public uint EyeInstanceId { get; private set; }
    public uint HairInstanceId { get; private set; }
    public uint CollarInstanceId { get; private set; }
    public uint BackdropInstanceId { get; private set; }

    public AssetHandle<AibouMaterial> PhysicalSkinMaterial { get; private set; }
    public AssetHandle<AibouMaterial> StylizedMToonMaterial { get; private set; }
    public AssetHandle<AibouMaterial> StylizedMToonNoOutlineMaterial { get; private set; }

    public ulong PoseVersion => _poseVersion;
    public ReadOnlySpan<float> CurrentMorphWeights => _currentMorphs;
    public ReadOnlySpan<float> PreviousMorphWeights => _previousMorphs;
    public Matrix4x4 CurrentHeadBone => _currentBones[HeadBoneIndex];
    public Matrix4x4 PreviousHeadBone => _previousBones[HeadBoneIndex];

    public void RegisterAndPopulate(ContentManager content, RenderScene scene, string backendTag)
    {
        AssetHandle<AibouMesh> headMesh = content.RegisterMesh(BuildMorphedHeadMesh());
        AssetHandle<AibouMesh> eyeMesh = content.RegisterMesh(BuildEyeMesh());
        AssetHandle<AibouMesh> hairMesh = content.RegisterMesh(GroomMeshBuilder.BuildMesh(BuildPortraitGroom()));
        AssetHandle<AibouMesh> collarMesh = content.RegisterMesh(BuildCollarMesh());
        AssetHandle<AibouMesh> backdropMesh = content.RegisterMesh(BuildBackdropMesh());

        AibouMaterial physicalSkin = new()
        {
            Name = $"GpuPortraitSkin-{backendTag}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.76f, 0.56f, 0.45f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.38f, [MaterialParameterNames.Metallic] = 0f }
        };
        SkinDiffusionProfile.FromPreset(SkinDiffusionPreset.Caucasian).ApplyTo(physicalSkin);
        new CharacterLightControls
        {
            RimColor = new Vector3(1f, 0.92f, 0.85f),
            RimBoost = 0.35f,
            BacklightBoost = 0.45f,
            IndirectScale = 1.0f,
            ShadowTint = new Vector3(0.95f, 0.82f, 0.78f),
            ShadowTintWeight = 0.15f
        }.ApplyTo(physicalSkin);

        AibouMaterial stylizedSkin = new()
        {
            Name = $"GpuPortraitMToon-{backendTag}",
            ShadingModel = MaterialShadingModel.MToon,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.80f, 0.72f, 1f),
                [MaterialParameterNames.ShadeColor] = new Vector4(0.72f, 0.48f, 0.46f, 1f)
            },
            Scalars =
            {
                [MaterialParameterNames.ShadeShift] = -0.05f,
                [MaterialParameterNames.Toony] = 0.85f,
                [MaterialParameterNames.OutlineWidth] = 0.008f
            }
        };

        AibouMaterial stylizedSkinNoOutline = new()
        {
            Name = $"GpuPortraitMToonNoOutline-{backendTag}",
            ShadingModel = MaterialShadingModel.MToon,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.80f, 0.72f, 1f),
                [MaterialParameterNames.ShadeColor] = new Vector4(0.72f, 0.48f, 0.46f, 1f)
            },
            Scalars =
            {
                [MaterialParameterNames.ShadeShift] = -0.05f,
                [MaterialParameterNames.Toony] = 0.85f,
                [MaterialParameterNames.OutlineWidth] = 0f
            }
        };

        AibouMaterial eyeMat = new()
        {
            Name = $"GpuPortraitEye-{backendTag}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.18f, 0.38f, 0.62f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.08f, [MaterialParameterNames.Metallic] = 0f }
        };
        EyeOpticsProfile.Default.ApplyTo(eyeMat);

        AibouMaterial hairMat = new()
        {
            Name = $"GpuPortraitHair-{backendTag}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.20f, 0.13f, 0.09f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.30f, [MaterialParameterNames.Metallic] = 0f }
        };
        HairFiberProfile.Default.ApplyTo(hairMat);

        AibouMaterial collarMat = new()
        {
            Name = $"GpuPortraitCollar-{backendTag}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.22f, 0.28f, 0.42f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.72f, [MaterialParameterNames.Metallic] = 0f }
        };
        FabricMaterialProfile.Default.ApplyTo(collarMat);

        AibouMaterial backdropMat = new()
        {
            Name = $"GpuPortraitBackdrop-{backendTag}",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.65f, 0.65f, 0.65f, 1f) },
            Scalars = { [MaterialParameterNames.Roughness] = 0.90f, [MaterialParameterNames.Metallic] = 0f }
        };

        var faceMap = content.RegisterTexture(BuildPortraitMap(eyes: false));
        physicalSkin.Textures[MaterialParameterNames.BaseColor] = faceMap;
        stylizedSkin.Textures[MaterialParameterNames.BaseColor] = faceMap;
        stylizedSkinNoOutline.Textures[MaterialParameterNames.BaseColor] = faceMap;
        eyeMat.Textures[MaterialParameterNames.BaseColor] = content.RegisterTexture(BuildPortraitMap(eyes: true));
        PhysicalSkinMaterial = content.RegisterMaterial(physicalSkin);
        StylizedMToonMaterial = content.RegisterMaterial(stylizedSkin);
        StylizedMToonNoOutlineMaterial = content.RegisterMaterial(stylizedSkinNoOutline);
        AssetHandle<AibouMaterial> eyeHandle = content.RegisterMaterial(eyeMat);
        AssetHandle<AibouMaterial> hairHandle = content.RegisterMaterial(hairMat);
        AssetHandle<AibouMaterial> collarHandle = content.RegisterMaterial(collarMat);
        AssetHandle<AibouMaterial> backdropHandle = content.RegisterMaterial(backdropMat);

        Matrix4x4 identity = Matrix4x4.Identity;
        HeadInstanceId = scene.AddInstance(headMesh, PhysicalSkinMaterial, in identity, _deformationHandle);
        EyeInstanceId = scene.AddInstance(eyeMesh, eyeHandle, in identity, _deformationHandle);
        HairInstanceId = scene.AddInstance(hairMesh, hairHandle, in identity, _deformationHandle);
        CollarInstanceId = scene.AddInstance(collarMesh, collarHandle, in identity, _deformationHandle);
        BackdropInstanceId = scene.AddInstance(backdropMesh, backdropHandle, in identity);
    }

    public void AdvancePose(float headYawRadians, float headPitchRadians, float jawOpenWeight, float smileWeight)
    {
        Array.Copy(_currentBones, _previousBones, _currentBones.Length);
        Array.Copy(_currentMorphs, _previousMorphs, _currentMorphs.Length);

        Matrix4x4 rot = Matrix4x4.CreateFromYawPitchRoll(headYawRadians, headPitchRadians, 0f);
        _currentBones[NeckBoneIndex] = Matrix4x4.Identity;
        _currentBones[HeadBoneIndex] =
            Matrix4x4.CreateTranslation(-HeadPivot) * rot * Matrix4x4.CreateTranslation(HeadPivot);

        _currentMorphs[0] = Math.Clamp(jawOpenWeight, 0f, 1f);
        _currentMorphs[1] = Math.Clamp(smileWeight, 0f, 1f);
        _poseVersion++;
    }

    public void HoldCurrentPose()
    {
        Array.Copy(_currentBones, _previousBones, _currentBones.Length);
        Array.Copy(_currentMorphs, _previousMorphs, _currentMorphs.Length);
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
            new BoundingSphere(HeadCenter, 0.45f),
            _poseVersion);
        return true;
    }

    private static AibouMesh BuildMorphedHeadMesh()
    {
        const int rings = 32;
        const int slices = 48;
        int vertCount = (rings + 1) * (slices + 1);
        var vertices = new AibouVertex[vertCount];
        var jawDelta = new Vector3[vertCount];
        var jawNormal = new Vector3[vertCount];
        var smileDelta = new Vector3[vertCount];
        var smileNormal = new Vector3[vertCount];

        int v = 0;
        for (int r = 0; r <= rings; r++)
        {
            float vFrac = (float)r / rings;
            float theta = vFrac * MathF.PI;
            float sinT = MathF.Sin(theta);
            float cosT = MathF.Cos(theta);

            for (int s = 0; s <= slices; s++)
            {
                float uFrac = (float)s / slices;
                float phi = uFrac * MathF.PI * 2f;
                Vector3 unit = new(sinT * MathF.Cos(phi), cosT, sinT * MathF.Sin(phi));
                Vector3 local = new(unit.X * 0.135f, unit.Y * 0.165f, unit.Z * 0.145f);
                Vector3 normal = Vector3.Normalize(new Vector3(unit.X / 0.135f, unit.Y / 0.165f, unit.Z / 0.145f));
                vertices[v] = new AibouVertex
                {
                    Position = HeadCenter + local,
                    Normal = normal,
                    Tangent = new Vector4(-MathF.Sin(phi), 0f, MathF.Cos(phi), 1f),
                    TexCoord = new Vector2(uFrac, vFrac),
                    Color = Vector4.One,
                    BoneIndex0 = HeadBoneIndex,
                    BoneWeights = new Vector4(1f, 0f, 0f, 0f)
                };

                if (unit.Y < -0.15f && unit.Z > 0.25f)
                {
                    float w = Math.Clamp((-unit.Y - 0.15f) * 2.2f, 0f, 1f);
                    jawDelta[v] = new Vector3(0f, -0.032f * w, 0.016f * w);
                    jawNormal[v] = new Vector3(0f, -0.06f * w, 0.02f * w);
                }

                if (MathF.Abs(unit.X) > 0.2f && unit.Y > -0.35f && unit.Y < 0.05f && unit.Z > 0.25f)
                {
                    float w = Math.Clamp((MathF.Abs(unit.X) - 0.2f) * 2.0f, 0f, 1f);
                    smileDelta[v] = new Vector3(MathF.Sign(unit.X) * 0.016f * w, 0.014f * w, 0.012f * w);
                    smileNormal[v] = new Vector3(0f, 0.05f * w, 0.02f * w);
                }

                v++;
            }
        }

        var indices = new uint[rings * slices * 6];
        int idx = 0;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < slices; s++)
            {
                uint i0 = (uint)(r * (slices + 1) + s);
                uint i1 = i0 + 1;
                uint i2 = i0 + (uint)(slices + 1);
                uint i3 = i2 + 1;
                indices[idx++] = i0;
                indices[idx++] = i1;
                indices[idx++] = i2;
                indices[idx++] = i1;
                indices[idx++] = i3;
                indices[idx++] = i2;
            }
        }

        return new AibouMesh
        {
            Name = "GpuPortraitMorphedHead",
            Vertices = vertices,
            Indices = indices,
            MorphTargets =
            [
                new AibouMorphTarget { Name = "JawOpen", PositionDeltas = jawDelta, NormalDeltas = jawNormal },
                new AibouMorphTarget { Name = "Smile", PositionDeltas = smileDelta, NormalDeltas = smileNormal }
            ]
        };
    }

    private static AibouTexture BuildPortraitMap(bool eyes)
    {
        const int width = 512;
        const int height = 256;
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            float theta = (y + 0.5f) * MathF.PI / height;
            for (int x = 0; x < width; x++)
            {
                float phi = (x + 0.5f) * MathF.Tau / width;
                float u = MathF.Sin(theta) * MathF.Cos(phi);
                float v = MathF.Cos(theta);
                float z = MathF.Sin(theta) * MathF.Sin(phi);
                float brow = (MathF.Abs(u) - 0.36f) / 0.21f;
                float smile = u / 0.38f;
                int rgb = 0xffffff;
                if (eyes)
                {
                    rgb = z > 0.93f ? 0x101322 : z > 0.72f ? 0x379ca6 : 0xffffff;
                }
                else if (v > 0.42f + 0.23f * z ||
                    (z > 0.4f && MathF.Abs(brow) < 1f && MathF.Abs(v - 0.39f + 0.06f * brow * brow) < 0.035f))
                {
                    rgb = 0x432a20;
                }
                else if (z > 0.4f && MathF.Abs(smile) < 1f && MathF.Abs(v + 0.4f - 0.12f * smile * smile) < 0.045f)
                {
                    rgb = 0x71192a;
                }
                int index = (y * width + x) * 4;
                pixels[index] = (byte)(rgb >> 16);
                pixels[index + 1] = (byte)((rgb >> 8) & 255);
                pixels[index + 2] = (byte)(rgb & 255);
                pixels[index + 3] = 255;
            }
        }
        return new AibouTexture { Width = width, Height = height, RgbaPixels = pixels };
    }

    private static AibouMesh BuildEyeMesh()
    {
        const int rings = 32;
        const int slices = 48;
        int vertsPerEye = (rings + 1) * (slices + 1);
        var vertices = new AibouVertex[vertsPerEye * 2];
        var indices = new uint[rings * slices * 6 * 2];

        Vector3[] eyeCenters =
        [
            new(-0.048f, 1.645f, 0.132f),
            new(0.048f, 1.645f, 0.132f)
        ];

        int vOut = 0;
        int iOut = 0;
        for (int e = 0; e < 2; e++)
        {
            uint baseV = (uint)vOut;
            for (int r = 0; r <= rings; r++)
            {
                float vf = (float)r / rings;
                float theta = vf * MathF.PI;
                for (int s = 0; s <= slices; s++)
                {
                    float uf = (float)s / slices;
                    float phi = uf * MathF.PI * 2f;
                    Vector3 unit = new(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
                    vertices[vOut++] = new AibouVertex
                    {
                        Position = eyeCenters[e] + unit * 0.024f,
                        Normal = unit,
                        Tangent = new Vector4(-MathF.Sin(phi), 0f, MathF.Cos(phi), 1f),
                        TexCoord = new Vector2(uf, vf),
                        Color = Vector4.One,
                        BoneIndex0 = HeadBoneIndex,
                        BoneWeights = new Vector4(1f, 0f, 0f, 0f)
                    };
                }
            }

            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < slices; s++)
                {
                    uint i0 = baseV + (uint)(r * (slices + 1) + s);
                    uint i1 = i0 + 1;
                    uint i2 = i0 + (uint)(slices + 1);
                    uint i3 = i2 + 1;
                    indices[iOut++] = i0;
                    indices[iOut++] = i1;
                    indices[iOut++] = i2;
                    indices[iOut++] = i1;
                    indices[iOut++] = i3;
                    indices[iOut++] = i2;
                }
            }
        }

        return new AibouMesh
        {
            Name = "GpuPortraitEyes",
            Vertices = vertices,
            Indices = indices
        };
    }

    private static AibouGroom BuildPortraitGroom()
    {
        var strands = new GroomStrand[32];
        for (int i = 0; i < strands.Length; i++)
        {
            float angle = -1.15f + (2.30f * i / (strands.Length - 1));
            Vector3 root = new(MathF.Sin(angle) * 0.08f, 1.785f - 0.04f * angle * angle, MathF.Cos(angle) * 0.045f);
            strands[i] = new GroomStrand
            {
                ClumpId = i / 3,
                BoneIndex = HeadBoneIndex,
                RootWidth = 0.024f,
                TipWidth = 0.008f,
                SelfShadowOpacity = 0.85f,
                ControlPoints =
                [
                    root,
                    root + new Vector3(MathF.Sin(angle) * 0.035f, -0.015f, 0.053f),
                    root + new Vector3(MathF.Sin(angle) * 0.052f + 0.015f, -0.07f, 0.087f * MathF.Cos(angle))
                ]
            };
        }

        var cards = new GroomCard[6];
        for (int i = 0; i < cards.Length; i++)
        {
            float angle = -0.95f + (1.90f * i / (cards.Length - 1));
            Vector3 root = new(MathF.Sin(angle) * 0.105f, 1.775f - 0.05f * angle * angle, MathF.Cos(angle) * 0.08f);
            Vector3 normal = Vector3.Normalize(new Vector3(MathF.Sin(angle), 0.15f, MathF.Cos(angle)));
            cards[i] = new GroomCard
            {
                ClumpId = i,
                BoneIndex = HeadBoneIndex,
                HalfWidth = 0.028f,
                SelfShadowOpacity = 0.80f,
                CenterLine =
                [
                    root,
                    root + new Vector3(MathF.Sin(angle) * 0.015f, -0.025f, 0.035f),
                    root + new Vector3(MathF.Sin(angle) * 0.020f, -0.065f, 0.05f)
                ],
                Normals = [normal, normal, normal]
            };
        }

        return new AibouGroom
        {
            Name = "GpuPortraitHybridGroom",
            Representation = GroomRepresentation.Hybrid,
            HeadBoneIndex = HeadBoneIndex,
            SelfShadowDensity = 0.80f,
            Strands = strands,
            Cards = cards,
            Lods = AibouGroom.CreateDefaultLods(GroomRepresentation.Hybrid)
        };
    }

    private static AibouMesh BuildCollarMesh()
    {
        const int slices = 20;
        var vertices = new AibouVertex[(slices + 1) * 2];
        var indices = new uint[slices * 6];

        for (int s = 0; s <= slices; s++)
        {
            float uf = (float)s / slices;
            float phi = uf * MathF.PI * 2f;
            float cx = MathF.Cos(phi);
            float sz = MathF.Sin(phi);
            Vector3 n = Vector3.Normalize(new Vector3(cx, 0.15f, sz));
            Vector4 t = new(-sz, 0f, cx, 1f);

            int top = s * 2;
            int bot = top + 1;
            vertices[top] = new AibouVertex
            {
                Position = new Vector3(cx * 0.12f, 1.44f, sz * 0.11f),
                Normal = n,
                Tangent = t,
                TexCoord = new Vector2(uf, 0f),
                Color = Vector4.One,
                BoneIndex0 = NeckBoneIndex,
                BoneWeights = new Vector4(1f, 0f, 0f, 0f)
            };
            vertices[bot] = new AibouVertex
            {
                Position = new Vector3(cx * 0.19f, 1.32f, sz * 0.16f),
                Normal = n,
                Tangent = t,
                TexCoord = new Vector2(uf, 1f),
                Color = Vector4.One,
                BoneIndex0 = NeckBoneIndex,
                BoneWeights = new Vector4(1f, 0f, 0f, 0f)
            };
        }

        int idx = 0;
        for (int s = 0; s < slices; s++)
        {
            uint t0 = (uint)(s * 2);
            uint b0 = t0 + 1;
            uint t1 = t0 + 2;
            uint b1 = t0 + 3;
            indices[idx++] = t0;
            indices[idx++] = b0;
            indices[idx++] = t1;
            indices[idx++] = t1;
            indices[idx++] = b0;
            indices[idx++] = b1;
        }

        return new AibouMesh
        {
            Name = "GpuPortraitCollar",
            Vertices = vertices,
            Indices = indices
        };
    }

    private static AibouMesh BuildBackdropMesh()
    {
        const float z = -0.35f;
        Vector4 tangent = new(1f, 0f, 0f, 1f);
        AibouVertex[] vertices =
        [
            new() { Position = new(-0.90f, 1.00f, z), Normal = Vector3.UnitZ, Tangent = tangent, TexCoord = new(0f, 1f), Color = Vector4.One },
            new() { Position = new(0.90f, 1.00f, z), Normal = Vector3.UnitZ, Tangent = tangent, TexCoord = new(1f, 1f), Color = Vector4.One },
            new() { Position = new(0.90f, 2.30f, z), Normal = Vector3.UnitZ, Tangent = tangent, TexCoord = new(1f, 0f), Color = Vector4.One },
            new() { Position = new(-0.90f, 2.30f, z), Normal = Vector3.UnitZ, Tangent = tangent, TexCoord = new(0f, 0f), Color = Vector4.One }
        ];
        uint[] indices = [0, 1, 2, 0, 2, 3];

        return new AibouMesh
        {
            Name = "GpuPortraitShadowBackdrop",
            Vertices = vertices,
            Indices = indices
        };
    }
}

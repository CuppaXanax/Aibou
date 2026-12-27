using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content.Assets;
using Aibou.RHI;
using Aibou.Rendering.Materials;
using Aibou.Shaders;
using Aibou.VFX.Shaders;

namespace Aibou.VFX;

/// <summary>Draws indexed mesh geometry directly from resident GPU particle transforms.</summary>
public sealed class VFXMeshParticleRenderer
{
    private Vector4 _baseColor = Vector4.One;
    private Vector3 _emissive;
    private RHITextureHandle _baseColorTexture;

    /// <summary>Metallic factor shared by instances rendered by this renderer.</summary>
    public float Metallic { get; set; }

    /// <summary>Perceptual roughness shared by instances rendered by this renderer.</summary>
    public float Roughness { get; set; } = 0.5f;

    /// <summary>Base-color factor shared by instances rendered by this renderer.</summary>
    public Vector4 BaseColor
    {
        get => _baseColor;
        set => _baseColor = value;
    }

    /// <summary>Emissive factor shared by instances rendered by this renderer.</summary>
    public Vector3 Emissive
    {
        get => _emissive;
        set => _emissive = value;
    }

    /// <summary>Optional resolved base-color texture; an invalid handle selects the shader's white fallback.</summary>
    public RHITextureHandle BaseColorTexture
    {
        get => _baseColorTexture;
        set => _baseColorTexture = value;
    }

    /// <summary>
    /// Applies the standard PBR factors from an Aibou material. Resolve its optional base-color asset texture
    /// through the content manager and pass the resulting RHI handle in <paramref name="baseColorTexture"/>.
    /// </summary>
    public void SetMaterial(AibouMaterial material, RHITextureHandle baseColorTexture = default)
    {
        ArgumentNullException.ThrowIfNull(material);
        Vector4 baseColor = material.GetVector(MaterialParameterNames.BaseColor, Vector4.One);
        Vector4 emissive = material.GetVector(MaterialParameterNames.Emissive);
        BaseColor = baseColor;
        Metallic = material.GetScalar(MaterialParameterNames.Metallic);
        Roughness = material.GetScalar(MaterialParameterNames.Roughness, 0.5f);
        Emissive = new Vector3(emissive.X, emissive.Y, emissive.Z)
            * MathF.Max(0f, material.GetScalar(MaterialParameterNames.EmissiveStrength, 1f));
        BaseColorTexture = baseColorTexture;
    }

    /// <summary>Applies the resolved PBR factors and base-color texture of a render-side material instance.</summary>
    public void SetMaterial(MaterialInstance material)
    {
        ArgumentNullException.ThrowIfNull(material);
        Vector4 baseColor = material.Params.BaseColor;
        Vector4 emissive = material.Params.EmissiveCutoff;
        BaseColor = baseColor;
        Metallic = material.Params.Surface.X;
        Roughness = material.Params.Surface.Y;
        Emissive = new Vector3(emissive.X, emissive.Y, emissive.Z);
        BaseColorTexture = material.BaseColorTexture;
    }

    /// <summary>Draws a GPU particle prefix as velocity-aligned, scene-lit instances.</summary>
    public void Draw(IRHICommandList commands, GpuParticlePool particles, GpuVFXMesh mesh,
        RHIPipelineHandle pipeline, in Matrix4x4 viewProjection, VFXSceneLighting sceneLighting,
        uint activeCount = uint.MaxValue, Vector3 cameraPosition = default)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(mesh);
        ObjectDisposedException.ThrowIf(!pipeline.IsValid, this);

        ref readonly Matrix4x4 m = ref viewProjection;
        var camera = new VFXMeshParticleShader.Camera
        {
            X = new Float4(m.M11, m.M21, m.M31, m.M41),
            Y = new Float4(m.M12, m.M22, m.M32, m.M42),
            Z = new Float4(m.M13, m.M23, m.M33, m.M43),
            W = new Float4(m.M14, m.M24, m.M34, m.M44),
            Position = Pack(cameraPosition)
        };
        VFXSceneLighting scene = sceneLighting;
        var lighting = new VFXMeshParticleShader.Lighting
        {
            SunDirection = Pack(scene.SunDirection),
            SunColor = Pack(scene.SunColor),
            Ambient = Pack(scene.Ambient),
            Material = new Float4(Math.Clamp(Metallic, 0f, 1f), Math.Clamp(Roughness, 0.04f, 1f), 0f, 0f),
            BaseColor = new Float4(_baseColor.X, _baseColor.Y, _baseColor.Z, _baseColor.W),
            Emissive = new Float4(_emissive.X, _emissive.Y, _emissive.Z, 0f),
            TextureEnabled = _baseColorTexture.IsValid ? 1u : 0u,
            PointPositionRange0 = PackPosition(scene.Point0),
            PointColor0 = PackColor(scene.Point0),
            PointPositionRange1 = PackPosition(scene.Point1),
            PointColor1 = PackColor(scene.Point1),
            PointPositionRange2 = PackPosition(scene.Point2),
            PointColor2 = PackColor(scene.Point2),
            PointPositionRange3 = PackPosition(scene.Point3),
            PointColor3 = PackColor(scene.Point3)
        };

        commands.SetPipeline(pipeline);
        VFXMeshParticleShader.Bindings.SetView(commands, in camera);
        VFXMeshParticleShader.Bindings.SetLights(commands, in lighting);
        commands.SetShaderTexture(0, 6, _baseColorTexture.IsValid ? _baseColorTexture : particles.WhiteTexture);
        particles.BindReadOnly(commands, 0, 1);
        mesh.Bind(commands, 0, 3, 4, 0, 5);
        commands.DrawInstanced(mesh.IndexCount, Math.Min(activeCount, particles.Count));
    }

    private static Float4 PackPosition(VFXPointLightData light) =>
        new(new Float3(light.Position.X, light.Position.Y, light.Position.Z), light.Range);

    private static Float4 PackColor(VFXPointLightData light) =>
        new(new Float3(light.Color.X, light.Color.Y, light.Color.Z), 1f);

    private static Float4 Pack(Vector3 value) => new(new Float3(value.X, value.Y, value.Z), 0f);
}

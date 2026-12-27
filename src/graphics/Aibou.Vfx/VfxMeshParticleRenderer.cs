using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Vfx.Shaders;

namespace Aibou.Vfx;

/// <summary>Draws indexed mesh geometry directly from resident GPU particle transforms.</summary>
public sealed class VfxMeshParticleRenderer
{
    /// <summary>Metallic factor shared by instances rendered by this renderer.</summary>
    public float Metallic { get; set; }

    /// <summary>Perceptual roughness shared by instances rendered by this renderer.</summary>
    public float Roughness { get; set; } = 0.5f;

    /// <summary>Draws a GPU particle prefix as velocity-aligned, scene-lit instances.</summary>
    public void Draw(IRhiCommandList commands, GpuParticlePool particles, GpuVfxMesh mesh,
        RhiPipelineHandle pipeline, in Matrix4x4 viewProjection, VfxSceneLighting sceneLighting,
        uint activeCount = uint.MaxValue, Vector3 cameraPosition = default)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(mesh);
        ObjectDisposedException.ThrowIf(!pipeline.IsValid, this);

        ref readonly Matrix4x4 m = ref viewProjection;
        var camera = new VfxMeshParticleShader.Camera
        {
            X = new Float4(m.M11, m.M21, m.M31, m.M41),
            Y = new Float4(m.M12, m.M22, m.M32, m.M42),
            Z = new Float4(m.M13, m.M23, m.M33, m.M43),
            W = new Float4(m.M14, m.M24, m.M34, m.M44),
            Position = Pack(cameraPosition)
        };
        VfxSceneLighting scene = sceneLighting;
        var lighting = new VfxMeshParticleShader.Lighting
        {
            SunDirection = Pack(scene.SunDirection),
            SunColor = Pack(scene.SunColor),
            Ambient = Pack(scene.Ambient),
            Material = new Float4(Math.Clamp(Metallic, 0f, 1f), Math.Clamp(Roughness, 0.04f, 1f), 0f, 0f),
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
        VfxMeshParticleShader.Bindings.SetView(commands, in camera);
        VfxMeshParticleShader.Bindings.SetLights(commands, in lighting);
        particles.BindReadOnly(commands, 0, 1);
        mesh.Bind(commands, 1, 0, 1, 1, 2);
        commands.DrawInstanced(mesh.IndexCount, Math.Min(activeCount, particles.Count));
    }

    private static Float4 PackPosition(VfxPointLightData light) =>
        new(new Float3(light.Position.X, light.Position.Y, light.Position.Z), light.Range);

    private static Float4 PackColor(VfxPointLightData light) =>
        new(new Float3(light.Color.X, light.Color.Y, light.Color.Z), 1f);

    private static Float4 Pack(Vector3 value) => new(new Float3(value.X, value.Y, value.Z), 0f);
}

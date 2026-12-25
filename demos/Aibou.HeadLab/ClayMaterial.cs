using Aibou.Shaders;
using Aibou.Samples.Materials;
using static Aibou.Shaders.ShaderMath;

namespace HeadLab;

[AibouShader("HeadLab/Clay")]
[ShaderAssetId("7bc1ec7c-1b71-42f0-a3e4-1d02180b1c11")]
[ShaderSurface("Clay", ShaderSurfaceFamily.Standard, AssetId = "7bc1ec7c-1b71-42f0-a3e4-1d02180b1c12")]
[SurfaceParameter("Kind", 0, 0f)]
[SurfaceParameter("Layers", 1, 255f)]
[SurfaceParameter("Facing", 2, 0f, 0f, 1f, 0f)]
internal static partial class ClayMaterial
{
    const float MeshScale = .16f;

    static Float4 Profile(float kind)
    {
        if (kind == 2f)
        {
            return ClaySurface.Burnished();
        }
        if (kind == 1f || kind == 5f)
        {
            return ClaySurface.Firm();
        }
        return ClaySurface.Soft();
    }

    static Float3 MaterialPoint(Float3 position, float kind)
    {
        Float3 center = kind > 3.5f
            ? new Float3(0f, .61f, -.013f)
            : new Float3(0f, 1.117f, .15f);
        return (position - center) / MeshScale;
    }

    [VertexModifier(.01f)]
    internal static Float3 Displace(
        Float3 restPosition,
        Float3 position,
        Float3 normal,
        Float2 texCoord,
        float time,
        Float4 custom0,
        Float4 custom1,
        Float4 custom2,
        Float4 custom3)
    {
        float kind = custom0.x;
        if (kind == 3f)
        {
            return new Float3(0f);
        }

        uint layers = (uint)Max(custom1.x, 0f);
        Float3 rest = MaterialPoint(restPosition, kind);
        float height = ClaySurface.Displacement(rest, Profile(kind), layers);
        return normal * (MeshScale * height);
    }

    [SurfaceEvaluator]
    internal static SurfaceValues Evaluate(SurfaceValues input)
    {
        float kind = input.Custom0.x;
        if (kind == 3f)
        {
            SurfaceValues eye = input;
            eye.Roughness = .19f;
            return eye;
        }

        uint layers = (uint)Max(input.Custom1.x, 0f);
        Float4 profile = Profile(kind);
        Float3 rest = MaterialPoint(input.RestPosition, kind);
        float height = Dot(input.ObjectPosition - input.RestPosition, input.RestNormal) / MeshScale;
        Float4 dx = Ddx(new Float4(rest, height));
        Float4 dy = Ddy(new Float4(rest, height));
        float footprint = Max(Length(dx.xyz), Length(dy.xyz));
        Float3 meshNormal = ClaySurface.DisplacedNormal(Normalize(input.Normal), dx, dy);
        Float4 finish = ClaySurface.FinishCustom0(
            rest, meshNormal, Saturate(Dot(meshNormal, Normalize(input.Custom2.xyz))), footprint, profile, layers);

        SurfaceValues output = input;
        output.Normal = finish.xyz;
        // Lift the matte clay's midtones; the reference used the atlas as display colour.
        Float3 tint = kind == 2f ? input.BaseColor : Sqrt(input.BaseColor) * new Float3(1.14f, 1.098f, 1.034f);
        output.BaseColor = ClaySurface.ApplyPigment(rest, tint, layers);
        if ((layers & ClaySurface.Wax) != 0u)
        {
            output.BaseColor *= new Float3(
                1f + profile.w * .05f,
                1f + profile.w * .015f,
                1f - profile.w * .035f);
        }
        if ((layers & ClaySurface.Highlights) != 0u)
        {
            float clayRoughness = Clamp(profile.z + (.32f - finish.w) * .32f, .24f, .9f);
            output.Roughness = Clamp(clayRoughness * .77f, .22f, .9f);
        }
        return output;
    }
}

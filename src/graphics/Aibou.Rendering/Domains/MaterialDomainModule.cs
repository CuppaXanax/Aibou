using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Rendering.Shaders.Modules.VertexFactoryModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Domains;

[ShaderModule]
internal static partial class MaterialDomainModule
{
    // Bits 16..18 of the transparent draw flags carry MaterialDomain, not a shader permutation.
    internal static uint DrawDomain() => (drawConst.DrawFlags >> 16) & 7u;

    internal static VSOutput DomainVertex(VSOutput vertex)
    {
        VSOutput result = vertex;
        uint domain = DrawDomain();
        if (domain == 4u)
        {
            Float2 canvas = vertex.WorldPos.xy / frameConst.ViewportRect.zw;
            result.Position = new Float4(canvas.x * 2.0f - 1.0f, 1.0f - canvas.y * 2.0f, 0.0f, 1.0f);
            return result;
        }

        // Remove lens shift and jitter from the projection axes before constructing a camera-facing basis.
        Float3 forward = Normalize(Mul(frameConst.ViewProj, new Float4(0.0f, 0.0f, 1.0f, 0.0f)).xyz);
        Float3 axisX = Mul(frameConst.ViewProj, new Float4(1.0f, 0.0f, 0.0f, 0.0f)).xyz;
        Float3 axisY = Mul(frameConst.ViewProj, new Float4(0.0f, 1.0f, 0.0f, 0.0f)).xyz;
        Float3 right = axisX - forward * Dot(axisX, forward);
        Float3 up = axisY - forward * Dot(axisY, forward);
        if (domain == 5u)
        {
            ObjectData obj = objectData[vertex.ObjectIndex];
            Float3 center = Mul(new Float4(0.0f, 0.0f, 0.0f, 1.0f), obj.World).xyz;
            float width = Length(Mul(new Float4(1.0f, 0.0f, 0.0f, 0.0f), obj.World).xyz);
            float height = Length(Mul(new Float4(0.0f, 1.0f, 0.0f, 0.0f), obj.World).xyz);
            result.WorldPos = center + Normalize(right) * ((vertex.TexCoord.x - 0.5f) * width)
                + Normalize(up) * ((0.5f - vertex.TexCoord.y) * height);
            result.WorldNormal = -forward;
            result.WorldTangent = new Float4(Normalize(right), 1.0f);
            result.Position = Mul(new Float4(result.WorldPos, 1.0f), frameConst.ViewProj);
            return result;
        }

        // Interpolate the world ray with unit forward depth, including orthographic origin offsets.
        Float2 ndc = vertex.TexCoord * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f);
        Float4 cameraClip = Mul(new Float4(frameConst.CameraPos.xyz, 1.0f), frameConst.ViewProj);
        Float4 forwardClip = Mul(new Float4(forward, 0.0f), frameConst.ViewProj);
        Float3 dx = right / Dot(right, right);
        Float3 dy = up / Dot(up, up);
        result.WorldPos = frameConst.CameraPos.xyz + dx * (ndc.x * cameraClip.w - cameraClip.x)
            + dy * (ndc.y * cameraClip.w - cameraClip.y);
        result.RestPosition = forward + dx * (ndc.x * forwardClip.w - forwardClip.x)
            + dy * (ndc.y * forwardClip.w - forwardClip.y);
        result.Position = new Float4(ndc, 0.0f, 1.0f);
        return result;
    }

    internal static SurfaceInput ProjectDomain(SurfaceInput surface, out float pathLength)
    {
        SurfaceInput result = surface;
        ObjectData obj = objectData[surface.ObjectIndex];
        Float3 center = Mul(new Float4(0.0f, 0.0f, 0.0f, 1.0f), obj.World).xyz;
        Float3 x = Mul(new Float4(1.0f, 0.0f, 0.0f, 0.0f), obj.World).xyz;
        Float3 y = Mul(new Float4(0.0f, 1.0f, 0.0f, 0.0f), obj.World).xyz;
        Float3 z = Mul(new Float4(0.0f, 0.0f, 1.0f, 0.0f), obj.World).xyz;
        Float3 scaleSquared = new Float3(Dot(x, x), Dot(y, y), Dot(z, z));
        Float3 origin = Mul(obj.World, new Float4(surface.WorldPos - center, 0.0f)).xyz / scaleSquared;
        Float3 ray = Mul(obj.World, new Float4(surface.RestPosition, 0.0f)).xyz / scaleSquared;
        float depth = SampleSceneDepth(surface.TexCoord);
        pathLength = 0.0f;
        float t = depth;
        if (DrawDomain() == 2u)
        {
            Float3 receiver = Abs(origin + ray * depth);
            if (depth <= 0.0f || depth >= 100000.0f || Max(receiver.x, Max(receiver.y, receiver.z)) > 0.5f)
            {
                Discard();
            }
        }
        else
        {
            // Intersect the oriented unit box and stop at the nearest opaque surface.
            Float3 safeRay = new Float3(Abs(ray.x) < 0.0000001f ? 0.0000001f : ray.x,
                Abs(ray.y) < 0.0000001f ? 0.0000001f : ray.y, Abs(ray.z) < 0.0000001f ? 0.0000001f : ray.z);
            Float3 a = (new Float3(-0.5f) - origin) / safeRay;
            Float3 b = (new Float3(0.5f) - origin) / safeRay;
            Float3 lo = Min(a, b);
            Float3 hi = Max(a, b);
            float start = Max(0.0f, Max(lo.x, Max(lo.y, lo.z)));
            float end = Min(depth, Min(hi.x, Min(hi.y, hi.z)));
            if (end <= start)
            {
                Discard();
            }
            pathLength = (end - start) * Length(surface.RestPosition);
            t = (start + end) * 0.5f;
        }
        result.WorldPos = surface.WorldPos + surface.RestPosition * t;
        result.ObjectPosition = origin + ray * t;
        result.RestPosition = result.ObjectPosition;
        result.ViewDir = -Normalize(surface.RestPosition);
        result.TexCoord = result.ObjectPosition.xy * new Float2(1.0f, -1.0f) + new Float2(0.5f);
        result.AffineTexCoord = result.TexCoord;
        return result;
    }
}

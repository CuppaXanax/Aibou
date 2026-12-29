using static Aibou.Samples.Materials.ClaySurface;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace MarshallDemo;

[AibouShader("Marshall")]
internal static partial class Marshall
{
    internal struct Pose
    {
        public Float4 Motion; // height, stretch, yaw, blink
        public Float4 Build;  // radius, rounding, details, reveal
        public Float4 Pointer;
        public Float4 Lens;
        public Float4 Rig; // body growth, controls, expression, jump
        public Float4 LeftRoot, LeftElbow, LeftHand;
        public Float4 RightRoot, RightElbow, RightHand;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0, DynamicOffset = true)]
    internal static Pose C;

    [ShaderBinding(1, 0)]
    static GpuTexture2D<Float4> Prints;

    [ShaderBinding(2, 0)]
    static GpuSampler LinearWrap;

    internal struct Varyings
    {
        [SvPosition] public Float4 Position;
        public Float2 UV;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    internal static Varyings VS([SvVertexId] uint id)
    {
        Float2 uv = new Float2((id << 1) & 2u, id & 2u);
        Varyings o;
        o.Position = new Float4(uv * new Float2(2f, -2f) + new Float2(-1f, 1f), 0f, 1f);
        o.UV = uv;
        return o;
    }

    static Float3 Local(Float3 p)
    {
        p.y -= C.Motion.x - .26f;
        p.y /= C.Motion.y;
        p.x *= Sqrt(C.Motion.y);
        float a = C.Motion.z;
        return new Float3(p.x * Cos(a) - p.z * Sin(a), p.y, p.x * Sin(a) + p.z * Cos(a));
    }

    static float Body(Float3 p)
    {
        Float3 q = Abs(p) - C.Build.y;
        return Length(Max(q, new Float3(0f))) - C.Build.x;
    }

    static float Capsule(Float3 p, Float3 a, Float3 b, float radius)
    {
        Float3 axis = b - a;
        float t = Saturate(Dot(p - a, axis) / Max(.00001f, Dot(axis, axis)));
        return Length(p - a - axis * t) - radius;
    }

    static float Blend(float a, float b, float k)
    {
        float h = Max(k - Abs(a - b), 0f);
        return Min(a, b) - h * h / (4f * k);
    }

    static float ArmDistance(Float3 p, Float3 root, Float3 elbow, Float3 hand)
    {
        // Sweep one constant-radius section along a quadratic spine. The IK elbow
        // steers the tangent without putting a ball or a seam in the surface.
        Float3 axis = hand - root;
        Float3 a = elbow - root;
        Float3 bend = axis - 2f * a;
        float t = Saturate(Dot(p - root, axis) / Max(.0001f, Dot(axis, axis)));
        for (int i = 0; i < 4; i++)
        {
            Float3 offset = root + t * (2f * a + t * bend) - p;
            Float3 tangent = 2f * (a + t * bend);
            float slope = Dot(tangent, tangent) + 2f * Dot(offset, bend);
            t = Saturate(t - Dot(offset, tangent) / Max(.05f, slope));
        }
        return Length(root + t * (2f * a + t * bend) - p) - .174f;
    }

    static float LegDistance(Float3 p)
    {
        // A straight cylinder with a small rolled edge and a nearly flat sole.
        Float3 hip = new Float3(.292f, -1.62f, 0f);
        Float3 sole = new Float3(.292f + .13f * C.Rig.w, -2.52f + .09f * C.Rig.w, .04f);
        Float3 axis = Normalize(sole - hip);
        Float3 v = p - (hip + sole) * .5f;
        float along = Dot(v, axis);
        float radial = Length(v - axis * along);
        Float2 q = new Float2(radial - .19f, Abs(along) - .5f * Length(sole - hip)) + new Float2(.092f);
        return Min(Max(q.x, q.y), 0f) + Length(Max(q, new Float2(0f))) - .092f;
    }

    static float Figure(Float3 p)
    {
        float head = Body(p);
        if (C.Rig.x <= 0f)
        {
            return head;
        }
        float grow = C.Rig.x;
        Float3 q = (p + new Float3(0f, .63f, 0f)) / Max(.001f, grow) - new Float3(0f, .63f, 0f);
        float belly = Capsule(q, new Float3(0f, -.94f, 0f), new Float3(0f, -1.47f, 0f), .454f - .056f * Smoothstep(-1.53f, -.85f, q.y));
        float leg = LegDistance(new Float3(Abs(q.x), q.y, q.z));
        float left = ArmDistance(q, C.LeftRoot.xyz, C.LeftElbow.xyz, C.LeftHand.xyz);
        float right = ArmDistance(q, C.RightRoot.xyz, C.RightElbow.xyz, C.RightHand.xyz);
        float hips = Blend(belly, leg, .153f);
        float seam = Abs(q.x) - .482f - .13f * C.Rig.w;
        float lower = -Blend(-hips, -seam, .07f);
        float trunk = Blend(Lerp(hips, lower, Smoothstep(-2.04f, -1.82f, q.y)), Min(left, right), .105f);
        return Blend(head, trunk * grow, .048f);
    }

    static Float3 FigureNormal(Float3 p)
    {
        Float2 k = new Float2(.002f, -.002f);
        return Normalize(k.xyy * Figure(p + k.xyy) + k.yyx * Figure(p + k.yyx)
            + k.yxy * Figure(p + k.yxy) + k.xxx * Figure(p + k.xxx));
    }

    // Orthographic projection in the same space as the ray origins.
    static Float2 Project(Float3 p)
    {
        float x = p.x * Cos(C.Motion.z) + p.z * Sin(C.Motion.z);
        return new Float2(x / Sqrt(C.Motion.y), p.y * C.Motion.y + C.Motion.x - .26f);
    }

    static float Link(Float2 p, Float2 a, Float2 b)
    {
        Float2 v = b - a;
        return Length(p - a - v * Saturate(Dot(p - a, v) / Max(.0001f, Dot(v, v))));
    }

    // First-order distance to an ellipse keeps the projected wire thickness uniform.
    static float Hoop(Float2 p, Float2 radii)
    {
        Float2 u = p / radii;
        return Abs(Length(u) - 1f) * Length(u) / Max(.001f, Length(u / radii)) + Max(0f, .3f - Length(u));
    }

    static float Cuff(Float2 p, Float2 axis)
    {
        Float2 v = axis / Max(.001f, Length(axis));
        return Hoop(new Float2(Dot(p, v), p.x * v.y - p.y * v.x), new Float2(.081f, .235f));
    }

    static float Octagon(Float2 p, Float2 size, Float2 bevel)
    {
        Float2 q = Abs(p) - size;
        return Abs(Max(Max(q.x, q.y), Dot(q + bevel * .5f, new Float2(bevel.y, bevel.x)) / Length(bevel)));
    }

    static Float3 Wire(Float3 color, float distance, Float3 tint)
    {
        Float3 edge = Lerp(color, tint * .22f, .8f * Ink(distance - .014f));
        return Lerp(edge, tint, Ink(distance - .0085f));
    }

    static float SideControls(Float2 p, Float2 root, Float2 elbow, Float2 hand, float side)
    {
        Float2 wrist = Lerp(hand, elbow, .14f);
        float arm = Min(Cuff(p - wrist, hand - elbow), Cuff(p - elbow, hand - root));
        Float2 foot = Project(new Float3(side * (.292f + .13f * C.Rig.w), -2.47f + .09f * C.Rig.w, .04f));
        Float2 local = p - foot;
        local.x += side * local.y * .42f;
        return Min(arm, Octagon(local, new Float2(.261f, .114f), new Float2(.079f, .043f)));
    }

    static Float3 Controls(Float3 color, Float2 p)
    {
        Float3 gold = new Float3(1f, .84f, .11f);
        Float2 floorPos = p + new Float2(0f, 2.79f);
        float stage = Octagon(floorPos, new Float2(1.08f, .31f), new Float2(.36f, .16f));
        Float2 tip = new Float2(0f, -.246f);
        float arrow = Min(Link(floorPos, tip, new Float2(0f, -.08f)), Link(new Float2(Abs(floorPos.x), floorPos.y), tip, new Float2(.105f, -.175f)));
        float halo = Hoop(p - Project(new Float3(0f, .89f, 0f)), new Float2(.46f, .074f));
        float neck = Hoop(p - Project(new Float3(0f, -.79f, 0f)), new Float2(.4f, .087f));
        float waist = Hoop(p - Project(new Float3(0f, -1.31f, 0f)), new Float2(.547f, .113f));
        float hips = Octagon(p - Project(new Float3(0f, -1.64f, 0f)), new Float2(.61f, .127f), new Float2(.192f, .088f));
        Float3 overlay = Wire(color, Min(Min(stage, arrow), Min(halo, Min(neck, waist))), gold);
        overlay = Wire(overlay, hips, new Float3(1f, .48f, .065f));
        float left = SideControls(p, Project(C.LeftRoot.xyz), Project(C.LeftElbow.xyz), Project(C.LeftHand.xyz), -1f);
        float right = SideControls(p, Project(C.RightRoot.xyz), Project(C.RightElbow.xyz), Project(C.RightHand.xyz), 1f);
        overlay = Wire(overlay, left, new Float3(1f, .13f, .25f));
        overlay = Wire(overlay, right, new Float3(.13f, .47f, 1f));
        return Lerp(color, overlay, C.Rig.y);
    }

    internal static float Trace(Float3 origin)
    {
        float depth = 0f;
        for (int i = 0; i < 84; i++)
        {
            Float3 p = origin - new Float3(0f, 0f, depth);
            Float3 pos = Local(p);
            float d = Figure(pos);
            if (Abs(d) < .065f)
            {
                d -= Displacement(pos, Soft(), All);
            }
            if (d < .0006f)
            {
                return depth;
            }
            depth += .65f * d;
            if (depth > 6f)
            {
                break;
            }
        }
        return -1f;
    }

    static float Ink(float d) => 1f - Smoothstep(-.004f, .004f, d);

    static Float3 Paint(Float3 p)
    {
        Float3 cream = new Float3(1f, .965f, .86f);
        Float3 ink = new Float3(.16f, .125f, .23f);
        Float2 f = new Float2(Abs(p.x), p.y);
        Float2 eye = f - new Float2(.294f, -.01f);
        float h = .015f + .141f * C.Motion.w;
        Float3 col = Lerp(cream, new Float3(1f, .48f, .40f), Ink(Length((f - new Float2(.4f, -.195f)) * new Float2(1f, 1.76f)) - .112f));
        col = Lerp(col, ink, Ink(Length(eye * new Float2(1f, .076f / h)) - .076f));
        col = Lerp(col, new Float3(1f), C.Motion.w * Ink(Length(eye - new Float2(.007f, .045f)) - .032f));
        float smile = Length(new Float2(Max(f.x - .091f, 0f), f.y + .291f - 3.2f * Min(.0083f, f.x * f.x)));
        col = Lerp(col, ink, Ink(smile - .017f));
        float arc = Length(new Float2(Max(Abs(eye.x) - .108f, 0f), eye.y - .04f + 5.5f * Min(eye.x * eye.x, .012f)));
        Float3 joy = Lerp(cream, ink, Ink(arc - .022f));
        float mouth = Length((p.xy + new Float2(0f, .265f)) * new Float2(1f, 1.36f));
        joy = Lerp(joy, ink, Ink(mouth - .14f));
        joy = Lerp(joy, new Float3(1f, .45f, .43f), Ink(mouth - .119f) * Smoothstep(.26f, .32f, -p.y));
        col = Lerp(col, joy, C.Rig.z);
        return Lerp(cream, col, C.Build.z * Smoothstep(.28f, .36f, p.z) * Smoothstep(-.66f, -.48f, p.y));
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    internal static Float4 PS(Varyings input)
    {
        Float2 uv = (input.UV - new Float2(.5f)) * new Float2(3.18f, -3.18f);
        Float2 screen = uv;
        uv = uv * C.Lens.x + C.Lens.yz;
        Float3 origin = new Float3(uv, 3f);
        float t = Trace(origin);
        Float3 bg = new Float3(.02745f, .02745f, .06667f);
        float rad = Length(screen);
        float wash = Pow(Saturate(1f - rad * .64f), 2f);
        Float3 col = bg + new Float3(.39f, .25f, .77f) * wash;
        float shadow = Length((uv + new Float2(0f, 1.055f + 1.735f * C.Rig.x)) * new Float2(1f, 8f));
        col *= 1f - .76f * (1f - Smoothstep(.02f, .96f, shadow)) / (1f + Max(0f, C.Motion.x) * 3f);
        if (t >= 0f)
        {
            Float3 p = Local(new Float3(uv, 3f - t));
            Float3 n = FigureNormal(p);
            Float3 view = new Float3(-Sin(C.Motion.z), 0f, Cos(C.Motion.z));
            Float3 key = Normalize(new Float3(-1f, .36f, .28f));
            Float3 fill = Normalize(new Float3(.85f, .31f, .46f));
            Float3 back = Normalize(new Float3(.91f, .17f, -.21f));
            Float4 finish = Finish(Prints, LinearWrap, p * .82f, n, Saturate(Dot(n, view)), .003f * C.Lens.x, Soft(), All);
            Float3 lit = Shade(p, Paint(p) * .945f, Soft(), All, finish, view, key, fill, back, .5f, 1f);
            float chin = Smoothstep(-1.15f, -.77f, p.y) * (1f - Smoothstep(-.77f, -.66f, p.y));
            lit *= 1f - .28f * C.Rig.x * chin;
            float grid = Min(Abs(Frac(p.x * 6f) - .5f), Abs(Frac(p.y * 6f) - .5f));
            Float3 mesh = new Float3(.18f, .12f, .38f) + new Float3(.49f, .45f, .58f) * (1f - Smoothstep(.012f, .026f, grid));
            col = Lerp(mesh, lit, Smoothstep(p.y - .04f, p.y + .04f, C.Build.w + 2f * C.Rig.x));
        }
        if (C.Rig.y > 0f)
        {
            col = Controls(col, uv);
        }
        float cursor = Length(uv - C.Pointer.xy);
        float ring = Abs(cursor - C.Pointer.z);
        col = Lerp(col, new Float3(1f, .55f, .25f), C.Pointer.w * Max(Ink(cursor - .026f), Ink(ring - .006f)));
        return new Float4(Saturate(col), 1f);
    }
}

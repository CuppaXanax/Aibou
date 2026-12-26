using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Benchmarks;

[AibouShader(Name = "EveFleetOrbit")]
[ShaderProgram("Orbit", ShaderProgramKind.Compute, nameof(OrbitCS))]
internal static partial class EveFleetOrbitShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static OrbitConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<OrbitState> Orbits;

    [ShaderBinding(0, 2)]
    private static GpuRwStructuredBuffer<ShipInstance> Ships;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void OrbitCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint index = dtid.x;
        if (index >= Constants.TotalShips)
        {
            return;
        }

        OrbitState orbit = Orbits[index];
        const float TwoPi = 6.28318530718f;
        float angle = orbit.Angle + orbit.AngularSpeed * Constants.DeltaTime;
        angle -= TwoPi * ShaderMath.Floor(angle / TwoPi);
        orbit.Angle = angle;
        Orbits[index] = orbit;

        Float3 up = ShaderMath.Cross(orbit.V, orbit.U);
        float sin = ShaderMath.Sin(angle);
        float cos = ShaderMath.Cos(angle);
        ShipInstance instance;
        instance.Pos = (orbit.U * cos + orbit.V * sin) * orbit.OrbitRadius + up * orbit.Altitude;
        instance.Radius = Constants.ClassParams[orbit.Class & 3u].x;
        instance.Fwd = (orbit.V * cos - orbit.U * sin) * (orbit.AngularSpeed >= 0f ? 1f : -1f);
        instance.Class = orbit.Class & 3u;
        instance.Up = up;
        instance.Tint = orbit.Tint;
        Ships[index] = instance;
    }

    internal struct OrbitConstants
    {
        public Float4x4 ViewProj;
        [ArrayLength(6)]
        public GpuArray<Float4> Planes;
        public Float4 CamPosTime;
        public Float4 SunDirIntensity;
        public Float4 SunColor;
        [ArrayLength(16)]
        public GpuArray<UInt4> BucketInfo;
        [ArrayLength(4)]
        public GpuArray<Float4> ClassParams;
        public uint TotalShips;
        public float DeltaTime;
        public float ProjScaleY;
        public uint Pad0;
    }

    internal struct OrbitState
    {
        public float Angle;
        public float AngularSpeed;
        public float OrbitRadius;
        public float Altitude;
        public Float3 U;
        public float Tint;
        public Float3 V;
        public uint Class;
    }

    internal struct ShipInstance
    {
        public Float3 Pos;
        public float Radius;
        public Float3 Fwd;
        public uint Class;
        public Float3 Up;
        public float Tint;
    }
}

[AibouShader(Name = "EveFleetCull", RequiredFeatures = ShaderFeature.WaveOperations)]
[ShaderProgram("Clear", ShaderProgramKind.Compute, nameof(ClearCS))]
[ShaderProgram("Cull", ShaderProgramKind.Compute, nameof(CullCS))]
internal static partial class EveFleetCullShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static CullConstants Constants;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<ShipInstance> Ships;

    [ShaderBinding(0, 2)]
    private static GpuRwStructuredBuffer<uint> Visible;

    [ShaderBinding(0, 3)]
    private static GpuRwStructuredBuffer<IndirectArgs> Args;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(16, 1, 1)]
    public static void ClearCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint bucket = dtid.x;
        if (bucket >= 16u)
        {
            return;
        }

        UInt4 bucketInfo = Constants.BucketInfo[bucket];
        Args[bucket] = new IndirectArgs
        {
            IndexCount = bucketInfo.y,
            InstanceCount = 0u,
            StartIndex = bucketInfo.z,
            BaseVertex = unchecked((int)bucketInfo.w),
            StartInstance = 0u,
        };
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void CullCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint index = dtid.x;
        bool visible = index < Constants.TotalShips;
        ShipInstance ship = Ships[ShaderMath.Min(index, Constants.TotalShips - 1u)];
        for (uint plane = 0u; plane < 6u; plane++)
        {
            visible = visible && ShaderMath.Dot(Constants.Planes[plane].xyz, ship.Pos) + Constants.Planes[plane].w >= -ship.Radius;
        }

        uint bucket = 0u;
        if (visible)
        {
            Float4 clip = ShaderMath.Mul(new Float4(ship.Pos, 1f), Constants.ViewProj);
            float projectedPixels = (ship.Radius * 2f * Constants.ProjScaleY) / ShaderMath.Max(clip.w, 0.01f);
            uint lod = projectedPixels >= 150f ? 0u : (projectedPixels >= 50f ? 1u : (projectedPixels >= 16f ? 2u : 3u));
            bucket = (ship.Class & 3u) * 4u + lod;
        }

        // Each iteration retires the first active lane's entire bucket. A
        // coherent wave therefore needs one allocation, not 16 ballots.
        while (visible)
        {
            uint bucketIndex = ShaderMath.WaveReadLaneFirst(bucket);
            bool mine = bucket == bucketIndex;
            uint waveCount = ShaderMath.WaveActiveCountBits(mine);
            uint lanePrefix = ShaderMath.WavePrefixCountBits(mine);
            uint waveBase = 0u;
            if (ShaderMath.WaveIsFirstLane())
            {
                GpuInterlocked.Add(ref Args[bucketIndex].InstanceCount, waveCount, out waveBase);
            }

            waveBase = ShaderMath.WaveReadLaneFirst(waveBase);
            if (mine)
            {
                Visible[Constants.BucketInfo[bucketIndex].x + waveBase + lanePrefix] = index;
                visible = false;
            }
        }
    }

    internal struct CullConstants
    {
        public Float4x4 ViewProj;
        [ArrayLength(6)]
        public GpuArray<Float4> Planes;
        public Float4 CamPosTime;
        public Float4 SunDirIntensity;
        public Float4 SunColor;
        [ArrayLength(16)]
        public GpuArray<UInt4> BucketInfo;
        [ArrayLength(4)]
        public GpuArray<Float4> ClassParams;
        public uint TotalShips;
        public float DeltaTime;
        public float ProjScaleY;
        public uint Pad0;
    }

    internal struct ShipInstance
    {
        public Float3 Pos;
        public float Radius;
        public Float3 Fwd;
        public uint Class;
        public Float3 Up;
        public float Tint;
    }

    internal struct IndirectArgs
    {
        public uint IndexCount;
        public uint InstanceCount;
        public uint StartIndex;
        public int BaseVertex;
        public uint StartInstance;
    }
}

[AibouShader(Name = "EveFleetDraw")]
[ShaderProgram("Draw", ShaderProgramKind.Graphics, nameof(ShipVS), nameof(ShipPS))]
[ShaderProgram("Proxy", ShaderProgramKind.Graphics, nameof(ProxyVS), nameof(ProxyPS))]
internal static partial class EveFleetDrawShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static DrawConstants Constants;

    [ConstantBuffer]
    [ShaderBinding(0, 1)]
    private static DrawBucketConstants DrawBucket;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<ShipInstance> Ships;

    [ShaderBinding(0, 3)]
    private static GpuStructuredBuffer<uint> Visible;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VertexOutput ShipVS(VertexInput input, [SvInstanceId] uint instanceId)
    {
        return TransformShip(input, instanceId);
    }

    private static VertexOutput TransformShip(VertexInput input, uint instanceId)
    {
        ShipInstance ship = Ships[Visible[DrawBucket.DrawBucketBase + instanceId]];
        Float3 right = ShaderMath.Cross(ship.Up, ship.Fwd);
        Float3 worldPosition = right * input.Position.x + ship.Up * input.Position.y + ship.Fwd * input.Position.z + ship.Pos;
        return new VertexOutput
        {
            Position = ShaderMath.Mul(new Float4(worldPosition, 1f), Constants.ViewProj),
            WorldPosition = worldPosition,
            Normal = right * input.Normal.x + ship.Up * input.Normal.y + ship.Fwd * input.Normal.z,
            Color = input.Color,
            Material = new Float3(input.MetalRough.x, input.MetalRough.y, ship.Tint),
        };
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget(0)]
    public static Float4 ShipPS(VertexOutput input)
    {
        return ShadeShip(input);
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static ProxyOutput ProxyVS(VertexInput input, [SvInstanceId] uint instanceId)
    {
        VertexOutput ship = TransformShip(input, instanceId);
        return new ProxyOutput
        {
            Position = ship.Position,
            WorldPosition = ship.WorldPosition,
            Normal = ship.Normal,
            Color = ship.Color,
            Material = ship.Material
        };
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget(0)]
    public static Float4 ProxyPS(ProxyOutput input)
    {
        return ShadeShip(new VertexOutput
        {
            Position = input.Position,
            WorldPosition = input.WorldPosition,
            Normal = input.Normal,
            Color = input.Color,
            Material = input.Material
        });
    }

    private static Float4 ShadeShip(VertexOutput input)
    {
        Float3 normal = SafeNormalize(input.Normal, new Float3(0f, 1f, 0f));
        Float3 toCamera = Constants.CamPosTime.xyz - input.WorldPosition;
        Float3 view = SafeNormalize(toCamera, new Float3(0f, 0f, 1f));
        float tint = input.Material.z;
        if (input.Color.w > 0.5f)
        {
            float flicker = 0.86f + 0.14f * ShaderMath.Sin(Constants.CamPosTime.w * 31f + tint * 97f);
            float facing = 0.7f + 0.3f * ShaderMath.Saturate(ShaderMath.Dot(normal, view));
            return new Float4(input.Color.xyz * (input.Color.w * 0.22f * flicker * facing), 1f);
        }

        Float3 albedo = input.Color.xyz * ShaderMath.Lerp(0.85f, 1.15f, tint);
        float metallic = ShaderMath.Saturate(input.Material.x);
        float roughness = ShaderMath.Clamp(input.Material.y, 0.08f, 1f);
        float alpha = roughness * roughness;
        Float3 light = Constants.SunDirIntensity.xyz;
        Float3 halfVector = SafeNormalize(light + view, normal);
        float ndl = ShaderMath.Saturate(ShaderMath.Dot(normal, light));
        float ndv = ShaderMath.Clamp(ShaderMath.Dot(normal, view), 0.001f, 1f);
        float ndh = ShaderMath.Saturate(ShaderMath.Dot(normal, halfVector));
        float vdh = ShaderMath.Saturate(ShaderMath.Dot(view, halfVector));
        Float3 f0 = ShaderMath.Lerp(new Float3(0.04f, 0.04f, 0.04f), albedo, metallic);
        Float3 fresnel = FresnelSchlick(f0, vdh);
        Float3 diffuse = (new Float3(1f, 1f, 1f) - fresnel) * (1f - metallic);
        Float3 sun = Constants.SunColor.xyz * Constants.SunDirIntensity.w;
        Float3 color = (diffuse * albedo / Pi + DistributionGgx(ndh, alpha) * VisibilitySmith(ndv, ndl, alpha) * fresnel) * sun * ndl;
        Float3 sky = new(0.10f, 0.13f, 0.21f);
        Float3 ground = new(0.035f, 0.030f, 0.045f);
        Float3 ambient = ShaderMath.Lerp(ground, sky, normal.y * 0.5f + 0.5f);
        Float3 reflection = ShaderMath.Reflect(-view, normal);
        Float3 environment = ShaderMath.Lerp(ground, sky * 1.8f, ShaderMath.Saturate(reflection.y * 0.5f + 0.5f));
        float oneMinusNdv = ShaderMath.Saturate(1f - ndv);
        Float3 environmentFresnel = f0 + (ShaderMath.Max(1f - roughness, f0) - f0) * ShaderMath.Pow(oneMinusNdv, 5f);
        color += diffuse * albedo * ambient + environmentFresnel * environment * (1f - roughness * 0.6f);
        color += ShaderMath.Pow(oneMinusNdv, 4f) * new Float3(0.22f, 0.42f, 0.85f) * 0.5f;
        return new Float4(ShaderMath.Max(color, 0f), 1f);
    }

    private const float Pi = 3.14159265f;

    private static Float3 SafeNormalize(Float3 value, Float3 fallback)
    {
        float lengthSquared = ShaderMath.Dot(value, value);
        return lengthSquared > 1e-8f ? value * ShaderMath.Rsqrt(lengthSquared) : fallback;
    }

    private static float DistributionGgx(float ndh, float roughness)
    {
        float squared = roughness * roughness;
        float denominator = ndh * ndh * (squared - 1f) + 1f;
        return squared / (Pi * denominator * denominator);
    }

    private static float VisibilitySmith(float ndv, float ndl, float roughness)
    {
        float k = roughness * 0.5f;
        float gv = ndv / (ndv * (1f - k) + k);
        float gl = ndl / (ndl * (1f - k) + k);
        return gv * gl / ShaderMath.Max(4f * ndv * ndl, 1e-4f);
    }

    private static Float3 FresnelSchlick(Float3 f0, float vdh) =>
        f0 + (new Float3(1f, 1f, 1f) - f0) * ShaderMath.Pow(1f - vdh, 5f);

    internal struct DrawConstants
    {
        public Float4x4 ViewProj;
        [ArrayLength(6)]
        public GpuArray<Float4> Planes;
        public Float4 CamPosTime;
        public Float4 SunDirIntensity;
        public Float4 SunColor;
        [ArrayLength(16)]
        public GpuArray<UInt4> BucketInfo;
        [ArrayLength(4)]
        public GpuArray<Float4> ClassParams;
        public uint TotalShips;
        public float DeltaTime;
        public float ProjScaleY;
        public uint Pad0;
    }

    internal struct DrawBucketConstants
    {
        public uint DrawBucketBase;
        public uint DrawBucketId;
        public uint Pad0;
        public uint Pad1;
    }

    internal struct ShipInstance
    {
        public Float3 Pos;
        public float Radius;
        public Float3 Fwd;
        public uint Class;
        public Float3 Up;
        public float Tint;
    }

    internal struct VertexInput
    {
        [VertexInput("POSITION")]
        public Float3 Position;
        [VertexInput("NORMAL")]
        public Float3 Normal;
        [VertexInput("COLOR")]
        public Float4 Color;
        [VertexInput("TEXCOORD", 1)]
        public Float2 MetalRough;
    }

    internal struct ProxyOutput
    {
        [SvPosition]
        public Float4 Position;
        public Float3 WorldPosition;
        [NoInterpolation]
        public Float3 Normal;
        [NoInterpolation]
        public Float4 Color;
        [NoInterpolation]
        public Float3 Material;
    }

    internal struct VertexOutput
    {
        [SvPosition]
        public Float4 Position;
        public Float3 WorldPosition;
        public Float3 Normal;
        public Float4 Color;
        public Float3 Material;
    }
}

[AibouShader(Name = "EveFleetBackdrop")]
internal static partial class EveFleetBackdropShader
{
    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static BackdropConstants Constants;

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VertexOutput BackdropVS([SvVertexId] uint vertexId)
    {
        Float2 uv = new Float2((vertexId << 1) & 2u, vertexId & 2u);
        Float2 ndc = uv * new Float2(2f, -2f) + new Float2(-1f, 1f);
        return new VertexOutput { Position = new Float4(ndc, 1f, 1f), Ndc = ndc };
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget(0)]
    public static Float4 BackdropPS(VertexOutput input)
    {
        Float4 world = ShaderMath.Mul(new Float4(input.Ndc, 1f, 1f), Constants.InvViewProj);
        Float3 direction = ShaderMath.Normalize(world.xyz / world.w - Constants.CamPos.xyz);
        float noise = ValueNoise(direction * 2.3f) * 0.55f
            + ValueNoise(direction * 5.1f) * 0.3f
            + ValueNoise(direction * 11.7f) * 0.15f;
        float band = ShaderMath.Exp(-ShaderMath.Abs(direction.y - 0.18f * ShaderMath.Sin(direction.x * 2.7f + direction.z * 1.3f)) * 3.5f);
        float nebula = SmoothStep(0.38f, 0.85f, noise) * band;
        Float3 color = new Float3(0.004f, 0.005f, 0.010f)
            + nebula * ShaderMath.Lerp(new Float3(0.050f, 0.016f, 0.070f), new Float3(0.012f, 0.040f, 0.085f), ValueNoise(direction * 3.7f));
        return new Float4(color, 1f);
    }

    private static float Hash(Float3 value)
    {
        Float3 p = ShaderMath.Frac(value * 0.3183099f + 0.1f) * 17f;
        return ShaderMath.Frac(p.x * p.y * p.z * (p.x + p.y + p.z));
    }

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = ShaderMath.Saturate((value - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float ValueNoise(Float3 value)
    {
        Float3 cell = ShaderMath.Floor(value);
        Float3 f = ShaderMath.Frac(value);
        f = f * f * (new Float3(3f, 3f, 3f) - 2f * f);
        float x00 = ShaderMath.Lerp(Hash(cell), Hash(cell + new Float3(1f, 0f, 0f)), f.x);
        float x10 = ShaderMath.Lerp(Hash(cell + new Float3(0f, 1f, 0f)), Hash(cell + new Float3(1f, 1f, 0f)), f.x);
        float x01 = ShaderMath.Lerp(Hash(cell + new Float3(0f, 0f, 1f)), Hash(cell + new Float3(1f, 0f, 1f)), f.x);
        float x11 = ShaderMath.Lerp(Hash(cell + new Float3(0f, 1f, 1f)), Hash(cell + new Float3(1f, 1f, 1f)), f.x);
        return ShaderMath.Lerp(ShaderMath.Lerp(x00, x10, f.y), ShaderMath.Lerp(x01, x11, f.y), f.z);
    }

    internal struct BackdropConstants
    {
        public Float4x4 InvViewProj;
        public Float4 CamPos;
    }

    internal struct VertexOutput
    {
        [SvPosition]
        public Float4 Position;
        public Float2 Ndc;
    }
}

using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Passes;

[AibouShader(Name = "AibouSceneVisibility", RequiredFeatures = ShaderFeature.BindlessResources)]
internal static partial class SceneVisibilityShader
{
    internal struct HiZConstants
    {
        public uint DepthIndex;
        public uint Width;
        public uint Height;
        public uint SourceWidth;
        public uint SourceHeight;
        public uint SourceOffset;
        public uint DestinationOffset;
        public uint LevelZero;
    }

    internal struct CullConstants
    {
        public Float4x4 ViewProjection;
        public Float4 CameraPositionNear;
        public Float4 CameraForwardBias;
        public Float4 Projection;
        public UInt4 Viewport;
        public UInt4 Dimensions;
        public uint CandidateOffset;
        public uint ArgumentsOffset;
        public uint HiZBaseScale;
        public uint Padding1;
    }

    internal struct VisibilityCandidate
    {
        public Float4 Sphere;
        public UInt4 Draw;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    internal static HiZConstants HiZ;

    [ShaderBinding(1, 0, BindlessIndexField = "HiZ.DepthIndex")]
    internal static GpuTexture2D<float> DepthTexture;

    [ShaderBinding(0, 2, Register = 0)]
    internal static GpuRwStructuredBuffer<uint> HiZDestination;

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static CullConstants Cull;

    [ShaderBinding(0, 1, Register = 0)]
    private static GpuStructuredBuffer<VisibilityCandidate> Candidates;

    [ShaderBinding(0, 2, Register = 1)]
    private static GpuStructuredBuffer<uint> HiZLevels;

    [ShaderBinding(0, 3, Register = 0)]
    private static GpuRwStructuredBuffer<uint> DrawArguments;

    [ShaderBinding(0, 4, Register = 1)]
    private static GpuRwStructuredBuffer<uint> VisibleObjectIndicesWrite;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void BuildHiZCS([SvDispatchThreadId] UInt3 id)
    {
        uint firstX = id.x * 2u;
        uint firstY = id.y * 2u;
        if (firstX >= HiZ.Width || firstY >= HiZ.Height)
        {
            return;
        }

        // Each lane owns all four children, so their parent needs no inter-lane barrier.
        float parentDepth = 0.0f;
        for (uint y = firstY; y < Min(firstY + 2u, HiZ.Height); y++)
        {
            for (uint x = firstX; x < Min(firstX + 2u, HiZ.Width); x++)
            {
                float depth = ReduceDepth(x * 2u, y * 2u);
                HiZDestination[HiZ.DestinationOffset + y * HiZ.Width + x] = AsUInt(depth);
                parentDepth = Max(parentDepth, depth);
            }
        }
        if (HiZ.Width > 1u || HiZ.Height > 1u)
        {
            uint parentOffset = HiZ.DestinationOffset + HiZ.Width * HiZ.Height;
            HiZDestination[parentOffset + id.y * ((HiZ.Width + 1u) / 2u) + id.x] = AsUInt(parentDepth);
        }
    }

    private static float ReduceDepth(uint sourceX, uint sourceY)
    {
        float maximumDepth = 0.0f;
        if (HiZ.LevelZero != 0u)
        {
            for (uint y = 0u; y < 2u; y++)
            {
                for (uint x = 0u; x < 2u; x++)
                {
                    uint sx = sourceX + x;
                    uint sy = sourceY + y;
                    if (sx < HiZ.SourceWidth && sy < HiZ.SourceHeight)
                    {
                        maximumDepth = Max(maximumDepth, DepthTexture.Load(new Int3((int)sx, (int)sy, 0)));
                    }
                }
            }
        }
        else
        {
            for (uint y = 0u; y < 2u; y++)
            {
                for (uint x = 0u; x < 2u; x++)
                {
                    uint sx = sourceX + x;
                    uint sy = sourceY + y;
                    if (sx < HiZ.SourceWidth && sy < HiZ.SourceHeight)
                    {
                        float depth = AsFloat(HiZDestination[HiZ.SourceOffset + sy * HiZ.SourceWidth + sx]);
                        maximumDepth = Max(maximumDepth, depth);
                    }
                }
            }
        }

        return maximumDepth;
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void CullDrawsCS([SvDispatchThreadId] UInt3 id)
    {
        uint draw = id.x;
        if (draw >= Cull.Dimensions.x)
        {
            return;
        }

        VisibilityCandidate candidate = Candidates[Cull.CandidateOffset + draw];
        uint args = Cull.ArgumentsOffset + candidate.Draw.y;
        uint remapOffset = candidate.Draw.z;
        uint objectIndex = candidate.Draw.x;
        Float4 sphere = candidate.Sphere;
        float radius = sphere.w;
        if (!(radius > 0.0f))
        {
            AppendVisible(args, remapOffset, objectIndex);
            return;
        }

        Float3 center = sphere.xyz;
        float viewDepth = Dot(center - Cull.CameraPositionNear.xyz, Cull.CameraForwardBias.xyz);
        float nearestDepth = viewDepth - radius;
        float sphereFarDepth = viewDepth + radius;
        float nearPlane = Cull.CameraPositionNear.w;
        float farPlane = Cull.Projection.z;
        float planeTolerance = Max(0.001f, radius * 0.0001f);
        if (sphereFarDepth < nearPlane - planeTolerance || nearestDepth > farPlane + planeTolerance)
        {
            return;
        }
        if (nearestDepth <= nearPlane)
        {
            AppendVisible(args, remapOffset, objectIndex);
            return;
        }

        Float4 clip = Mul(new Float4(center, 1.0f), Cull.ViewProjection);
        if (!(clip.w > 1e-5f))
        {
            AppendVisible(args, remapOffset, objectIndex);
            return;
        }

        Float2 ndc = clip.xy / clip.w;
        float radiusNdcX = Cull.Projection.w != 0.0f
            ? radius * Cull.Projection.x
            : radius * Cull.Projection.x / Max(viewDepth - radius, Cull.CameraPositionNear.w) *
                (1.0f + Abs(ndc.x) / Max(Cull.Projection.x, 1e-4f));
        float radiusNdcY = Cull.Projection.w != 0.0f
            ? radius * Cull.Projection.y
            : radius * Cull.Projection.y / Max(viewDepth - radius, Cull.CameraPositionNear.w) *
                (1.0f + Abs(ndc.y) / Max(Cull.Projection.y, 1e-4f));
        float minNdcX = ndc.x - radiusNdcX;
        float maxNdcX = ndc.x + radiusNdcX;
        float minNdcY = ndc.y - radiusNdcY;
        float maxNdcY = ndc.y + radiusNdcY;

        if (maxNdcX < -1.0f || minNdcX > 1.0f || maxNdcY < -1.0f || minNdcY > 1.0f)
        {
            return;
        }

        float viewportX = (float)Cull.Viewport.x;
        float viewportY = (float)Cull.Viewport.y;
        float viewportWidth = (float)Cull.Viewport.z;
        float viewportHeight = (float)Cull.Viewport.w;
        int minX = (int)Floor(viewportX + (minNdcX * 0.5f + 0.5f) * viewportWidth);
        int maxX = (int)Floor(viewportX + (maxNdcX * 0.5f + 0.5f) * viewportWidth);
        int minY = (int)Floor(viewportY + (0.5f - maxNdcY * 0.5f) * viewportHeight);
        int maxY = (int)Floor(viewportY + (0.5f - minNdcY * 0.5f) * viewportHeight);
        int viewportMinX = (int)viewportX;
        int viewportMinY = (int)viewportY;
        int viewportMaxX = Min(viewportMinX + (int)viewportWidth - 1, (int)Cull.Dimensions.y - 1);
        int viewportMaxY = Min(viewportMinY + (int)viewportHeight - 1, (int)Cull.Dimensions.z - 1);
        minX = Max(minX, viewportMinX);
        minY = Max(minY, viewportMinY);
        maxX = Min(maxX, viewportMaxX);
        maxY = Min(maxY, viewportMaxY);
        if (maxX < minX || maxY < minY)
        {
            return;
        }

        uint level = 0u;
        uint baseScale = Max(Cull.HiZBaseScale, 1u);
        uint spanX = ((uint)(maxX - minX + 1) + baseScale - 1u) / baseScale;
        uint spanY = ((uint)(maxY - minY + 1) + baseScale - 1u) / baseScale;
        uint span = Max(spanX, spanY);
        while (span > 2u && level + 1u < Cull.Dimensions.w)
        {
            span = (span + 1u) >> 1;
            level++;
        }

        uint levelScale = 1u << (int)level;
        uint scale = baseScale * levelScale;
        uint baseWidth = (Cull.Dimensions.y + baseScale - 1u) / baseScale;
        uint baseHeight = (Cull.Dimensions.z + baseScale - 1u) / baseScale;
        uint widthAtLevel = (baseWidth + levelScale - 1u) / levelScale;
        uint levelWidth = widthAtLevel == 0u ? 1u : widthAtLevel;
        uint x0 = (uint)minX / scale;
        uint y0 = (uint)minY / scale;
        uint x1 = (uint)maxX / scale;
        uint y1 = (uint)maxY / scale;
        if (x1 - x0 > 2u || y1 - y0 > 2u)
        {
            AppendVisible(args, remapOffset, objectIndex);
            return;
        }

        float farthestDepth = 0.0f;
        uint levelOffset = 0u;
        uint sourceWidth = baseWidth;
        uint sourceHeight = baseHeight;
        for (uint i = 0u; i < level; i++)
        {
            levelOffset += sourceWidth * sourceHeight;
            sourceWidth = (sourceWidth + 1u) / 2u;
            sourceHeight = (sourceHeight + 1u) / 2u;
        }
        for (uint y = y0; y <= y1; y++)
        {
            for (uint x = x0; x <= x1; x++)
            {
                farthestDepth = Max(farthestDepth, AsFloat(HiZLevels[levelOffset + y * levelWidth + x]));
            }
        }

        bool occluded = farthestDepth + Cull.CameraForwardBias.w < nearestDepth;
        if (!occluded)
        {
            AppendVisible(args, remapOffset, objectIndex);
        }
    }

    private static void AppendVisible(uint args, uint remapOffset, uint objectIndex)
    {
        GpuInterlocked.Add(ref DrawArguments[args + 1u], 1u, out uint visibleIndex);
        VisibleObjectIndicesWrite[remapOffset + visibleIndex] = objectIndex;
    }
}

#include "../Aibou/Bindings.hlsli"
#include "../Aibou/Surface.hlsli"
#include "../Aibou/Lighting/Csm.hlsli"
#include "../Aibou/Lighting/Pbr.hlsli"
#include "../Aibou/Lighting/MToon.hlsli"
#include <AibouSurface>

struct MeshletPayload
{
    uint MeshletIndex;
};

struct MeshletVertexOut
{
    float4 Position     : SV_POSITION;
    float3 WorldPos     : POSITION0;
    float3 WorldNormal  : NORMAL0;
    float4 WorldTangent : TANGENT0;
    float2 TexCoord     : TEXCOORD0;
    float4 Color        : COLOR0;
};

groupshared MeshletPayload s_Payload;

[numthreads(1, 1, 1)]
void MainAS(uint groupId : SV_GroupID)
{
    s_Payload.MeshletIndex = groupId;
    DispatchMesh(1, 1, 1, s_Payload);
}

[outputtopology("triangle")]
[numthreads(3, 1, 1)]
void MainMS(
    uint tid : SV_GroupThreadID,
    in payload MeshletPayload payload,
    out vertices MeshletVertexOut verts[3],
    out indices uint3 tris[1])
{
    SetMeshOutputCounts(3, 1);

    float xOffset = (payload.MeshletIndex == 0u) ? -0.45 : 0.45;
    float3 positions[3] =
    {
        float3(xOffset - 0.35, -0.35, 0.5),
        float3(xOffset + 0.35, -0.35, 0.5),
        float3(xOffset,         0.35, 0.5)
    };
    float2 uvs[3] =
    {
        float2(0.0, 1.0),
        float2(1.0, 1.0),
        float2(0.5, 0.0)
    };
    float4 color = (payload.MeshletIndex == 0u)
        ? float4(0.95, 0.15, 0.15, 1.0)
        : float4(0.15, 0.25, 0.95, 1.0);

    verts[tid].Position = float4(positions[tid], 1.0);
    verts[tid].WorldPos = positions[tid];
    verts[tid].WorldNormal = float3(0.0, 0.0, -1.0);
    verts[tid].WorldTangent = float4(1.0, 0.0, 0.0, 1.0);
    verts[tid].TexCoord = uvs[tid];
    verts[tid].Color = color;

    if (tid == 0u)
    {
        tris[0] = uint3(0, 1, 2);
    }
}

float4 MainPS(MeshletVertexOut input) : SV_TARGET0
{
    return input.Color;
}

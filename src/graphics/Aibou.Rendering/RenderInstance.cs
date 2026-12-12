using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

public struct RenderInstance
{
    public uint Id;
    public bool Active;
    public AssetHandle<AibouMesh> Mesh;
    public AssetHandle<AibouMaterial> Material;
    public Matrix4x4 WorldMatrix;
    public Matrix4x4 PreviousWorldMatrix;
    public DeformationHandle Deformation;
    public float LodBias;
    public int LastSelectedLod;
    public uint ViewMask;

    /// <summary>Head-bone forward direction; zero uses the mesh's world forward.</summary>
    public Vector3 HeadForward;

    /// <summary>Head-bone right direction; zero uses the mesh's world right.</summary>
    public Vector3 HeadRight;

    /// <summary>Per-character SDF face light direction; zero uses the scene's directional sunlight.</summary>
    public Vector3 FaceLightDirectionOverride { get; set; }
}

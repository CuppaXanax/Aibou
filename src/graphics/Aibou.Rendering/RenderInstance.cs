using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Rendering.Materials;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Rendering;

/// <summary>Per-frame renderable mesh/material instance with transforms, deformation state, LOD selection, view visibility, and light links.</summary>
public struct RenderInstance
{
    /// <summary>The ID.</summary>
    public uint Id;
    /// <summary>The active.</summary>
    public bool Active;
    /// <summary>The mesh.</summary>
    public AssetHandle<AibouMesh> Mesh;
    /// <summary>The material.</summary>
    public AssetHandle<AibouMaterial> Material;
    internal MaterialDomain DrawDomain;
    internal readonly MaterialDomain ResolveDomain(MaterialInstance material) =>
        DrawDomain == MaterialDomain.Surface ? material.Template.Domain : DrawDomain;
    internal MaterialCustomArray MaterialCustomOverrides;
    internal byte MaterialCustomOverrideMask;
    internal byte MaterialCustomScalarOverrideMask;
    /// <summary>The world matrix.</summary>
    public Matrix4x4 WorldMatrix;
    /// <summary>The previous world matrix.</summary>
    public Matrix4x4 PreviousWorldMatrix;
    /// <summary>Whether this instance has a previous rendered pose suitable for motion vectors.</summary>
    internal bool HasMotionHistory;
    /// <summary>The deformation.</summary>
    public DeformationHandle Deformation;
    /// <summary>The LOD bias.</summary>
    public float LodBias;
    /// <summary>The last selected LOD.</summary>
    public int LastSelectedLod;
    /// <summary>The view mask.</summary>
    public uint ViewMask;
    /// <summary>Local-light link mask; zero receives all local lights.</summary>
    public ushort LightLinkMask;
    /// <summary>
    /// When <see langword="true"/>, this receiver explicitly opts into sampling <see cref="RenderScene.BakedLightmap"/>
    /// via its UV2 channel (replacing sky/probe diffuse GI to avoid double counting). Defaults to <see langword="false"/>
    /// so unmapped or animated meshes with default UV2 <c>(0, 0)</c> preserve probe GI and never leak lightmap texels.
    /// </summary>
    public bool ReceiveBakedLightmap;

    /// <summary>Head-bone forward direction; zero uses the mesh's world forward.</summary>
    public Vector3 HeadForward;

    /// <summary>Head-bone right direction; zero uses the mesh's world right.</summary>
    public Vector3 HeadRight;

    /// <summary>Per-character SDF face light direction; zero uses the scene's directional sunlight.</summary>
    public Vector3 FaceLightDirectionOverride { get; set; }

    /// <summary>Whether <see cref="CharacterLightControls"/> overrides the material's character light controls.</summary>
    public bool HasCharacterLightControlsOverride;

    /// <summary>Per-instance character light controls override (rim, backlight, indirect scale, shadow tint).</summary>
    public CharacterLightControls CharacterLightControls;
}

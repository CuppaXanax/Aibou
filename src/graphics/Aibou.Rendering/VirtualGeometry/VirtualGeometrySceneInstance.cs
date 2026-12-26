using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.VirtualGeometry;
using Aibou.Core.Deformation;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>A cooked virtual mesh, bounded page residency, material, and per-instance motion state.</summary>
internal struct VirtualGeometrySceneInstance
{
    /// <summary>Generational scene handle.</summary>
    internal uint Id;
    /// <summary>Whether this slot is active.</summary>
    internal bool Active;
    /// <summary>The cooked cluster DAG.</summary>
    internal VirtualGeometryMesh Mesh;
    /// <summary>The caller-owned bounded residency pool.</summary>
    internal VirtualGeometryPagePool PagePool;
    /// <summary>The ordinary scene material.</summary>
    internal AssetHandle<AibouMaterial> Material;
    /// <summary>Optional skeletal and morph deformation handle evaluated via <see cref="IDeformationProvider"/>.</summary>
    internal DeformationHandle Deformation;
    /// <summary>Current instance transform.</summary>
    internal Matrix4x4 WorldMatrix;
    /// <summary>Previous rendered instance transform.</summary>
    internal Matrix4x4 PreviousWorldMatrix;
    /// <summary>Whether a previous rendered transform is available.</summary>
    internal bool HasMotionHistory;
    /// <summary>View visibility mask.</summary>
    internal uint ViewMask;
    /// <summary>Local-light link mask; zero receives all local lights.</summary>
    internal ushort LightLinkMask;
    /// <summary>Projected cluster error target used to choose the shared page-pool cut.</summary>
    internal float ErrorThresholdPixels;
}

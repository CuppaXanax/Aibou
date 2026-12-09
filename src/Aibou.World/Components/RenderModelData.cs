using Aibou.Content;
using Aibou.Content.Assets;

namespace Aibou.World.Components;

/// <summary>
/// Binds an <see cref="AibouModel"/> asset handle to an entity for batch synchronization to <see cref="Aibou.Rendering.RenderScene"/> during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public struct RenderModelData
{
    public AssetHandle<AibouModel> Model;
    public float LodBias;
    internal int BindingSlot;

    public static RenderModelData Create(AssetHandle<AibouModel> model, float lodBias = 1.0f) => new()
    {
        Model = model,
        LodBias = lodBias,
        BindingSlot = -1
    };
}

using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Physics;
using Aibou.Rendering;
using Aibou.World;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Shared runtime context passed to every <see cref="IShowcaseScene"/> across Desktop (D3D12) and Browser (WebGPU + MT-WASM).
/// </summary>
public sealed class ShowcaseContext
{
    public required RendererSubsystem Renderer { get; init; }
    public required ContentManager Content { get; init; }
    public required EntityWorld World { get; init; }
    public IPhysicsWorld3D? Physics { get; init; }
    public IAnimationSystem? Animation { get; init; }

    public float Elapsed { get; set; }
    public bool Paused { get; set; }

    public float Yaw { get; set; } = 0.55f;
    public float Pitch { get; set; } = 0.36f;
    public float Distance { get; set; } = 16.0f;
    public Vector3 Target { get; set; } = new(0f, 1.4f, 0f);

    public bool VrmDownloadPending { get; set; }
    internal Task<AssetHandle<AibouModel>>? Avatar { get; private set; }

    public void PreloadAvatar(string uri, bool generateTextureMips = true)
    {
        if (Avatar != null)
        {
            return;
        }

        Content.RegisterImporter(new VrmAssetImporter { GenerateLods = false });
        Avatar = Task.Run(async () =>
        {
            try
            {
                var handle = await Content.LoadModelAsync(uri);
                if (!generateTextureMips && Content.TryGetModel(handle, out var model) && model != null)
                {
                    foreach (var materialHandle in model.Materials)
                    {
                        if (!Content.TryGetMaterial(materialHandle, out var material) || material == null)
                        {
                            continue;
                        }

                        foreach (var textureHandle in material.Textures.Values)
                        {
                            if (Content.TryGetTexture(textureHandle, out var texture) && texture != null)
                            {
                                texture.GenerateMips = false;
                            }
                        }
                    }
                }
                return handle;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Avatar import failed: {error.Message}");
                return default;
            }
        });
    }

    public void SetCameraPreset(Vector3 target, float yaw, float pitch, float distance)
    {
        Target = target;
        Yaw = yaw;
        Pitch = pitch;
        Distance = distance;
    }
}

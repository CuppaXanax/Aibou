using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;

namespace Aibou.Interop.Native;

internal sealed class ManagedEngineWrapper : IDisposable
{
    public IAibouHost Host { get; }
    public IRhiDevice Rhi { get; }
    public IContentManager Content { get; }
    public IAnimationSystem Animation { get; }
    public RendererSubsystem Renderer { get; }
    public double LastCpuFrameMs;

    private readonly Dictionary<uint, AssetHandle<AibouModel>> _models = new();
    private uint _nextModelHandle = 1;

    public ManagedEngineWrapper(AibouEngineConfig cfg)
    {
        uint w = cfg.Width > 0 ? cfg.Width : 640;
        uint h = cfg.Height > 0 ? cfg.Height : 360;

        Host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o =>
            {
                o.InitialWidth = w;
                o.InitialHeight = h;
                o.AdapterPreference = (RhiAdapterPreference)cfg.AdapterPreference;
            })
            .AddContentSystem()
            .AddContentProvider(_ => new BuiltinMemoryProvider())
            .AddAnimationSystem()
            .AddRenderer(o =>
            {
                o.Width = w;
                o.Height = h;
                o.EnableTemporalJitter = cfg.EnableTemporalJitter != 0;
            })
            .Build();

        Host.Start();
        Rhi = Host.Services.GetRequiredService<IRhiDevice>();
        Content = Host.Services.GetRequiredService<IContentManager>();
        Animation = Host.Services.GetRequiredService<IAnimationSystem>();
        Renderer = Host.Services.GetRequiredService<RendererSubsystem>();
    }

    public uint LoadSample(uint kind)
    {
        string uri = kind == 1 ? "native-sample://avatar.vrm" : "native-sample://artifact.glb";
        var handle = Content.LoadModelAsync(uri).GetAwaiter().GetResult();
        uint id = _nextModelHandle++;
        _models[id] = handle;
        return id;
    }

    public bool TrySpawn(uint modelId, Vector3 pos, out uint instanceId)
    {
        instanceId = 0;
        if (!_models.TryGetValue(modelId, out var mh) || !Content.TryGetModel(mh, out var model) || model is null)
            return false;

        DeformationHandle def = DeformationHandle.None;
        if (model.Skeleton.IsValid)
        {
            def = Animation.CreateInstance(model.Skeleton, morphTargetCount: 3, baseBoundRadius: 0.7f);
            if (model.Animations.Length > 0)
            {
                Animation.PlayClip(def, model.Animations[0], loop: true);
            }
        }

        instanceId = Renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], Matrix4x4.CreateTranslation(pos), def);
        return true;
    }

    public void Dispose() => Host.Dispose();

    private sealed class BuiltinMemoryProvider : IContentProvider
    {
        public string Name => "NativeSampleProvider";
        public bool CanHandle(string uri) => uri.StartsWith("native-sample://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            byte[] data = uri.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)
                ? SampleAssetGenerator.GenerateVrm1HumanoidAvatar()
                : SampleAssetGenerator.GeneratePbrGltf2Glb();
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }
}

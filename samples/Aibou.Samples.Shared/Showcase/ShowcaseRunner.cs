using System.Numerics;
using Aibou.Core.Hosting;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Cross-platform showcase coordinator hosting the exact same 7 real <see cref="Aibou.Rendering.RendererSubsystem"/> scenes
/// across Windows D3D12 (<c>Aibou.Samples.ReferenceApp</c>) and Browser WebGPU + MT-WASM (<c>Aibou.Samples.WebDemo</c>).
/// </summary>
public sealed class ShowcaseRunner
{
    private readonly IShowcaseScene[] _scenes;
    private int _activeIndex = -1;
    private Vector3 _defaultTarget;
    private float _defaultYaw;
    private float _defaultPitch;
    private float _defaultDistance;

    public ShowcaseContext Context { get; }
    public IReadOnlyList<IShowcaseScene> Scenes => _scenes;
    public int ActiveSceneIndex => _activeIndex;
    public IShowcaseScene ActiveScene => _scenes[_activeIndex];
    public int ActiveEntityCount => _activeIndex >= 0 ? _scenes[_activeIndex].ActiveEntityCount : 0;

    public ShowcaseRunner(ShowcaseContext context, int initialSceneIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
        _scenes =
        [
            new ClusteredLightsShowcaseScene(),
            new ShaderGraphShowcaseScene(),
            new PhysicsTowerShowcaseScene(),
            new AnimeMToonShowcaseScene(),
            new EcsSwarmShowcaseScene(),
            new VFXShowcaseScene(),
            new DrawingShowcaseScene(),
            new SlimeShowcaseScene(),
            new StressShowcaseScene(),
        ];
        SelectScene(initialSceneIndex);
    }

    public void SelectScene(int index)
    {
        int next = ((index % _scenes.Length) + _scenes.Length) % _scenes.Length;
        if (next == _activeIndex)
        {
            return;
        }

        if (_activeIndex >= 0)
        {
            _scenes[_activeIndex].Exit(Context);
        }

        _activeIndex = next;
        _scenes[_activeIndex].Enter(Context);

        _defaultTarget = Context.Target;
        _defaultYaw = Context.Yaw;
        _defaultPitch = Context.Pitch;
        _defaultDistance = Context.Distance;
        ApplyCamera();
    }

    public void NextScene() => SelectScene(_activeIndex + 1);

    public void TriggerPrimaryAction()
    {
        if (_activeIndex >= 0)
        {
            _scenes[_activeIndex].TriggerPrimaryAction(Context);
        }
    }

    public void TogglePause() => Context.Paused = !Context.Paused;

    public void ResetCamera()
    {
        Context.Target = _defaultTarget;
        Context.Yaw = _defaultYaw;
        Context.Pitch = _defaultPitch;
        Context.Distance = _defaultDistance;
        ApplyCamera();
    }

    public void Update(float dt)
    {
        float clampedDt = MathF.Min(MathF.Max(dt, 0.0001f), 0.05f);
        if (!Context.Paused)
        {
            Context.Elapsed += clampedDt;
        }

        ApplyCamera();
        if (_activeIndex >= 0)
        {
            _scenes[_activeIndex].Update(Context, clampedDt);
        }
    }

    public void StepFrame(IAibouHost host, float dt)
    {
        ArgumentNullException.ThrowIfNull(host);
        Update(dt);
        host.RunFrames(1, MathF.Min(MathF.Max(dt, 0.0001f), 0.05f));
    }

    public void ApplyCamera()
    {
        ref var cam = ref Context.Renderer.Scene.Camera;
        cam.Position = SampleSceneSetup.ComputeOrbitCameraPosition(
            Context.Target,
            Context.Yaw,
            Context.Pitch,
            Context.Distance);
        cam.Target = Context.Target;
        cam.Up = Vector3.UnitY;
        cam.NearPlane = 0.1f;
        cam.FarPlane = 200f;
    }
}

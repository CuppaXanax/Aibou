using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DynamicHistoryTests
{
    [Fact]
    public void Resolve_ReprojectsUsingComputedPriorCameraPose()
    {
        var history = new DynamicHistory(4, 4, maxFrames: 8);
        CameraState camera = CreateCamera();
        RayHit hit = CreateHit(Vector3.Zero);

        history.BeginFrame(in camera, revision: 1, cut: false);
        history.Resolve(10, in hit, Vector3.Zero, reactivity: 0f);
        history.EndFrame();

        camera.Position = new Vector3(0.5f, 0f, 5f);
        camera.ViewMatrix = Matrix4x4.Identity;
        camera.UnjitteredViewProjectionMatrix = Matrix4x4.Identity;
        history.BeginFrame(in camera, revision: 1, cut: false);
        Vector3 resolved = history.Resolve(10, in hit, new Vector3(10f), reactivity: 0f);

        Assert.Equal(new Vector3(5f), resolved);
        Assert.Equal(1, history.Accepted);
        Assert.Equal(0, history.Rejected);
    }

    [Fact]
    public void BeginFrame_CameraCutRejectsPriorHistory()
    {
        var history = new DynamicHistory(4, 4, maxFrames: 8);
        CameraState camera = CreateCamera();
        RayHit hit = CreateHit(Vector3.Zero);

        history.BeginFrame(in camera, revision: 1, cut: false);
        history.Resolve(10, in hit, Vector3.Zero, reactivity: 0f);
        history.EndFrame();

        history.BeginFrame(in camera, revision: 1, cut: true);
        Vector3 resolved = history.Resolve(10, in hit, new Vector3(10f), reactivity: 0f);

        Assert.Equal(new Vector3(10f), resolved);
        Assert.Equal(0, history.Accepted);
        Assert.Equal(1, history.Rejected);
    }

    [Fact]
    public void BeginFrame_LightRevisionChangeRejectsPriorHistory()
    {
        var history = new DynamicHistory(4, 4, maxFrames: 8);
        CameraState camera = CreateCamera();
        RayHit hit = CreateHit(Vector3.Zero);

        history.BeginFrame(in camera, revision: 1, cut: false);
        history.Resolve(10, in hit, Vector3.Zero, reactivity: 0f);
        history.EndFrame();

        history.BeginFrame(in camera, revision: 2, cut: false);
        Vector3 resolved = history.Resolve(10, in hit, new Vector3(10f), reactivity: 0f);

        Assert.Equal(new Vector3(10f), resolved);
        Assert.Equal(0, history.Accepted);
        Assert.Equal(1, history.Rejected);
    }

    [Fact]
    public void Resolve_DynamicLightReactivitySuppressesStaleColor()
    {
        var history = new DynamicHistory(4, 4, maxFrames: 8);
        CameraState camera = CreateCamera();
        RayHit hit = CreateHit(Vector3.Zero);

        history.BeginFrame(in camera, revision: 1, cut: false);
        history.Resolve(10, in hit, Vector3.Zero, reactivity: 0f);
        history.EndFrame();

        history.BeginFrame(in camera, revision: 1, cut: false);
        Vector3 resolved = history.Resolve(10, in hit, new Vector3(10f), reactivity: 1f);

        Assert.Equal(new Vector3(10f), resolved);
        Assert.Equal(1, history.Accepted);
    }

    [Fact]
    public void Resolve_ClampsAccumulationToConfiguredFrameCount()
    {
        var history = new DynamicHistory(4, 4, maxFrames: 2);
        CameraState camera = CreateCamera();
        RayHit hit = CreateHit(Vector3.Zero);

        history.BeginFrame(in camera, revision: 1, cut: false);
        history.Resolve(10, in hit, Vector3.Zero, reactivity: 0f);
        history.EndFrame();

        history.BeginFrame(in camera, revision: 1, cut: false);
        Assert.Equal(new Vector3(5f), history.Resolve(10, in hit, new Vector3(10f), reactivity: 0f));
        history.EndFrame();

        history.BeginFrame(in camera, revision: 1, cut: false);
        Assert.Equal(new Vector3(7.5f), history.Resolve(10, in hit, new Vector3(10f), reactivity: 0f));
        history.EndFrame();

        history.BeginFrame(in camera, revision: 1, cut: false);
        Assert.Equal(new Vector3(8.75f), history.Resolve(10, in hit, new Vector3(10f), reactivity: 0f));
    }

    private static CameraState CreateCamera() => new()
    {
        Position = new Vector3(0f, 0f, 5f),
        Target = Vector3.Zero,
        Up = Vector3.UnitY,
        FovYRadians = MathF.PI / 2f,
        NearPlane = 0.1f,
        FarPlane = 100f,
        ViewportWidth = 4,
        ViewportHeight = 4,
        ViewMatrix = Matrix4x4.Identity,
        UnjitteredViewProjectionMatrix = Matrix4x4.Identity
    };

    private static RayHit CreateHit(Vector3 position) => new(
        InstanceId: 3,
        PrimitiveIndex: 7,
        MaterialId: 0,
        Distance: 5f,
        Barycentrics: Vector2.Zero,
        Position: position,
        GeometricNormal: Vector3.UnitZ,
        Normal: Vector3.UnitZ,
        Tangent: Vector4.Zero,
        TexCoord: Vector2.Zero,
        Color: Vector4.One,
        FrontFace: true,
        TextureLod: 0f,
        Alpha: 1f);
}

using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PathCameraTests
{
    [Fact]
    public void ThinLensRaysMeetOnTheFocusPlane()
    {
        PathCamera camera = CreateCamera() with { ApertureRadius = 0.4f, FocusDistance = 5f };

        RaySegment first = camera.Generate(70, 40, 100, 80, 0.5f, 0.5f, 0.5f, 0.5f, 0f);
        RaySegment second = camera.Generate(70, 40, 100, 80, 0.5f, 0.5f, 0.9f, 0.2f, 0f);

        Vector3 firstFocus = PointAtCameraDepth(first, 5f);
        Vector3 secondFocus = PointAtCameraDepth(second, 5f);
        Assert.InRange(Vector3.Distance(firstFocus, secondFocus), 0f, 1e-5f);
        Assert.NotEqual(first.Origin, second.Origin);
    }

    [Fact]
    public void ShutterTranslationMovesRayOriginAcrossExposure()
    {
        PathCamera camera = CreateCamera() with { ShutterTranslation = new Vector3(4f, 2f, -1f) };

        RaySegment open = camera.Generate(50, 40, 100, 80, 0.5f, 0.5f, 0.2f, 0.8f, 0f);
        RaySegment halfway = camera.Generate(50, 40, 100, 80, 0.5f, 0.5f, 0.2f, 0.8f, 0.5f);

        Assert.Equal(new Vector3(2f, 1f, -0.5f), halfway.Origin - open.Origin);
        Assert.InRange(Vector3.Distance(open.Direction, halfway.Direction), 0f, 1e-6f);
    }

    [Fact]
    public void ShutterPoseInterpolatesCameraPositionAndOrientation()
    {
        PathCamera camera = CreateCamera() with
        {
            Camera = CreateCamera().Camera with { Position = new Vector3(4f, 0f, 0f), Target = new Vector3(4.5f, 0f, -0.8660254f) },
            PreviousCamera = CreateCamera().Camera
        };

        RaySegment open = camera.Generate(50, 40, 100, 80, 0.5f, 0.5f, 0f, 0f, 0f);
        RaySegment middle = camera.Generate(50, 40, 100, 80, 0.5f, 0.5f, 0f, 0f, 0.5f);
        RaySegment close = camera.Generate(50, 40, 100, 80, 0.5f, 0.5f, 0f, 0f, 1f);

        Assert.Equal(Vector3.Zero, open.Origin);
        Assert.Equal(new Vector3(2f, 0f, 0f), middle.Origin);
        Assert.Equal(new Vector3(4f, 0f, 0f), close.Origin);
        Assert.True(close.Direction.X > open.Direction.X);
        Assert.True(middle.Direction.X > open.Direction.X && middle.Direction.X < close.Direction.X);
    }

    [Fact]
    public void PreparedCameraGeneratesTheSameRaysAsPublicGenerate()
    {
        PathCamera camera = CreateCamera() with { ApertureRadius = 0.2f, FocusDistance = 4f };
        PathCamera.Prepared prepared = camera.Prepare(100, 80);

        RaySegment direct = camera.Generate(35, 27, 100, 80, 0.3f, 0.7f, 0.8f, 0.1f, 0.6f);
        RaySegment cached = prepared.Generate(35, 27, 0.3f, 0.7f, 0.8f, 0.1f, 0.6f);

        Assert.Equal(direct, cached);
    }

    [Fact]
    public void ShiftedPerspectiveAndOrthographicProjectionGenerateExpectedRays()
    {
        CameraState shiftedState = CreateCamera().Camera;
        shiftedState.LensShift = new Vector2(0.15f, 0.1f);
        PathCamera shifted = CreateCamera() with
        {
            Camera = shiftedState
        };
        RaySegment shiftedCenter = shifted.Generate(50, 40, 100, 80, 0.5f, 0.5f, 0.5f, 0.5f, 0f);
        Assert.True(shiftedCenter.Direction.X < 0f);
        Assert.True(shiftedCenter.Direction.Y < 0f);

        CameraState orthographicState = CreateCamera().Camera;
        orthographicState.ProjectionType = CameraProjectionType.Orthographic;
        orthographicState.OrthographicHeight = 8f;
        orthographicState.LensShift = new Vector2(0.1f, -0.05f);
        PathCamera orthographic = new(orthographicState);

        RaySegment left = orthographic.Generate(10, 40, 100, 80, 0.5f, 0.5f, 0f, 0f, 0f);
        RaySegment right = orthographic.Generate(90, 40, 100, 80, 0.5f, 0.5f, 0.999f, 0f, 0f);
        Assert.Equal(left.Direction, right.Direction);
        Assert.True(left.Origin.X < right.Origin.X);
        Assert.InRange(Vector3.Distance(left.Direction, -Vector3.UnitZ), 0f, 1e-6f);
    }

    [Fact]
    public void GenerateRejectsOutOfRangeSamplesAndInvalidDimensions()
    {
        PathCamera camera = CreateCamera();

        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Generate(0, 0, 0, 10, 0f, 0f, 0f, 0f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Generate(0, 0, 10, 10, 1f, 0f, 0f, 0f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.Generate(10, 0, 10, 10, 0f, 0f, 0f, 0f, 0f));
    }

    [Fact]
    public void FingerprintChangesWhenRayAffectingSettingsChange()
    {
        PathCamera camera = CreateCamera();
        ulong fingerprint = camera.Fingerprint();

        Assert.Equal(fingerprint, CreateCamera().Fingerprint());
        Assert.NotEqual(fingerprint, (camera with { FocusDistance = 2f }).Fingerprint());
        Assert.NotEqual(fingerprint, (camera with { Camera = camera.Camera with { LensShift = Vector2.UnitX } }).Fingerprint());
    }

    private static PathCamera CreateCamera() => new(new CameraState
    {
        Position = Vector3.Zero,
        Target = -Vector3.UnitZ,
        Up = Vector3.UnitY,
        FovYRadians = MathF.PI / 3f,
        NearPlane = 0.1f,
        FarPlane = 100f,
        OrthographicHeight = 10f,
        ViewportWidth = 100,
        ViewportHeight = 80
    });

    private static Vector3 PointAtCameraDepth(in RaySegment ray, float depth) =>
        ray.Origin + ray.Direction * ((-depth - ray.Origin.Z) / ray.Direction.Z);
}

using System.Numerics;
using Aibou.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CameraProjectionTests
{
    [Fact]
    public void LegacyPerspectiveProjectionRetainsExistingFovMatrix()
    {
        CameraState camera = CreateCamera();
        float aspect = (float)camera.ViewportWidth / camera.ViewportHeight;

        camera.UpdateMatrices(0, enableJitter: false);

        Assert.Equal(
            Matrix4x4.CreatePerspectiveFieldOfView(camera.FovYRadians, aspect, camera.NearPlane, camera.FarPlane),
            camera.UnjitteredProjectionMatrix);
    }

    [Theory]
    [InlineData(16, 9)]
    [InlineData(9, 16)]
    public void PhysicalLensFitsVerticalGateAndProjectsDepthRange(int width, int height)
    {
        CameraState camera = CreateCamera((uint)width, (uint)height);
        camera.Lens = new PhysicalLens(50, 36, 24);
        camera.SensorFit = PhysicalSensorFit.Vertical;

        camera.UpdateMatrices(0, enableJitter: false);

        Assert.Equal(2.0 * Math.Atan(24.0 / 100.0), camera.GetEffectiveFovYRadians(), precision: 6);
        AssertDepthEndpoints(in camera);
        AssertProjectionRoundTrip(in camera, new Vector3(0.35f, -0.2f, -3f));
    }

    [Fact]
    public void ShiftedAndJitteredPerspectiveHaveDistinctMatricesAndRoundTrip()
    {
        CameraState camera = CreateCamera();
        camera.LensShift = new Vector2(0.1f, -0.05f);
        camera.ProjectionJitterPixels = new Vector2(0.25f, -0.25f);

        camera.UpdateMatrices(0, enableJitter: false);

        Assert.NotEqual(camera.UnjitteredProjectionMatrix, camera.ProjectionMatrix);
        AssertProjectionRoundTrip(in camera, new Vector3(0.4f, 0.2f, -4f));
        AssertDepthEndpoints(in camera);
    }

    [Fact]
    public void OrthographicProjectionSupportsShiftJitterDepthAndDistanceIndependentScale()
    {
        CameraState camera = CreateCamera();
        camera.ProjectionType = CameraProjectionType.Orthographic;
        camera.OrthographicHeight = 8f;
        camera.LensShift = new Vector2(0.12f, -0.08f);
        camera.ProjectionJitterPixels = new Vector2(-0.25f, 0.25f);

        camera.UpdateMatrices(0, enableJitter: false);

        AssertProjectionRoundTrip(in camera, new Vector3(2f, -1f, -12f));
        AssertDepthEndpoints(in camera);
        Assert.Equal(
            CameraMath.GetProjectedPixelsPerWorldUnit(in camera, 1f),
            CameraMath.GetProjectedPixelsPerWorldUnit(in camera, 50f));

        Vector4 boundsNear = CameraMath.GetViewSpaceBoundsAtDepth(in camera, 1f);
        Vector4 boundsFar = CameraMath.GetViewSpaceBoundsAtDepth(in camera, 50f);
        Assert.Equal(boundsNear, boundsFar);
    }

    [Fact]
    public void OrthographicCameraRejectsPhysicalLens()
    {
        CameraState camera = CreateCamera();
        camera.ProjectionType = CameraProjectionType.Orthographic;
        camera.Lens = new PhysicalLens(50, 36, 24);

        Assert.Throws<NotSupportedException>(() => camera.UpdateMatrices(0, enableJitter: false));
    }

    [Fact]
    public void ObliqueProjectionRejectsOrthographicMatrices()
    {
        Matrix4x4 projection = Matrix4x4.CreateOrthographic(16f, 9f, 0.1f, 100f);

        Assert.Throws<NotSupportedException>(
            () => CameraMath.CreateObliqueProjection(in projection, new Vector4(0f, 0f, -1f, -1f)));
    }

    [Fact]
    public void InvalidProjectionStateThrowsInvalidOperation()
    {
        CameraState camera = CreateCamera();
        camera.LensShift = new Vector2(float.NaN, 0f);
        Assert.Throws<InvalidOperationException>(() => camera.UpdateMatrices(0, enableJitter: false));

        camera = CreateCamera();
        camera.ProjectionType = CameraProjectionType.Orthographic;
        camera.OrthographicHeight = 0f;
        Assert.Throws<InvalidOperationException>(() => camera.UpdateMatrices(0, enableJitter: false));

        camera = CreateCamera();
        camera.NearPlane = 0f;
        Assert.Throws<InvalidOperationException>(() => camera.UpdateMatrices(0, enableJitter: false));

        camera = CreateCamera();
        camera.ProjectionType = (CameraProjectionType)int.MaxValue;
        Assert.Throws<InvalidOperationException>(() => camera.UpdateMatrices(0, enableJitter: false));

        camera = CreateCamera();
        camera.ProjectionJitterPixels = new Vector2(float.NaN, 0f);
        Assert.Throws<InvalidOperationException>(() => camera.UpdateMatrices(0, enableJitter: false));
    }

    [Fact]
    public void ProjectionFamilyChangeResetsPreviousFrameMatrices()
    {
        CameraState camera = CreateCamera();
        camera.UpdateMatrices(0, enableJitter: false);
        camera.UpdateMatrices(1, enableJitter: false);
        camera.ProjectionType = CameraProjectionType.Orthographic;
        camera.UpdateMatrices(2, enableJitter: false);

        Assert.Equal(camera.ViewProjectionMatrix, camera.PreviousViewProjectionMatrix);
        Assert.Equal(camera.UnjitteredViewProjectionMatrix, camera.PreviousUnjitteredViewProjectionMatrix);
    }

    [Fact]
    public void ExplicitHistoryResetSeedsCurrentMatrices()
    {
        CameraState camera = CreateCamera();
        camera.UpdateMatrices(0, enableJitter: false);
        camera.Position += Vector3.UnitX;
        camera.Target += Vector3.UnitX;
        camera.ResetHistory();
        camera.UpdateMatrices(1, enableJitter: false);

        Assert.Equal(camera.ViewProjectionMatrix, camera.PreviousViewProjectionMatrix);
        Assert.Equal(camera.UnjitteredViewProjectionMatrix, camera.PreviousUnjitteredViewProjectionMatrix);
    }

    private static CameraState CreateCamera(uint width = 1920, uint height = 1080) => new()
    {
        Position = Vector3.Zero,
        Target = -Vector3.UnitZ,
        Up = Vector3.UnitY,
        FovYRadians = MathF.PI / 3f,
        NearPlane = 0.1f,
        FarPlane = 100f,
        OrthographicHeight = 10f,
        ViewportWidth = width,
        ViewportHeight = height
    };

    private static void AssertProjectionRoundTrip(in CameraState camera, Vector3 viewPosition)
    {
        Matrix4x4 projection = camera.UnjitteredProjectionMatrix;
        Assert.True(Matrix4x4.Invert(projection, out Matrix4x4 inverse));
        Vector4 clip = Vector4.Transform(new Vector4(viewPosition, 1f), projection);
        Vector3 ndc = new(clip.X / clip.W, clip.Y / clip.W, clip.Z / clip.W);

        Vector3 roundTrip = CameraMath.UnprojectNdc(ndc, in inverse);

        Assert.InRange(Vector3.Distance(viewPosition, roundTrip), 0f, 1e-4f);
    }

    private static void AssertDepthEndpoints(in CameraState camera)
    {
        Matrix4x4 projection = camera.UnjitteredProjectionMatrix;
        Vector4 near = Vector4.Transform(new Vector4(0f, 0f, -camera.NearPlane, 1f), projection);
        Vector4 far = Vector4.Transform(new Vector4(0f, 0f, -camera.FarPlane, 1f), projection);

        Assert.InRange(MathF.Abs(near.Z / near.W), 0f, 1e-5f);
        Assert.InRange(MathF.Abs(far.Z / far.W - 1f), 0f, 1e-5f);
    }
}

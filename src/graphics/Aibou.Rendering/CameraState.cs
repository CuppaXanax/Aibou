using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

public struct CameraState
{
    public Vector3 Position;
    public Vector3 Target;
    public Vector3 Up;
    public float FovYRadians;
    public float NearPlane;
    public float FarPlane;
    public uint ViewportWidth;
    public uint ViewportHeight;
    public Vector2 JitterOffset;

    public Matrix4x4 ViewMatrix;
    public Matrix4x4 ProjectionMatrix;
    public Matrix4x4 ViewProjectionMatrix;
    public Matrix4x4 PreviousViewProjectionMatrix;

    public static CameraState CreateDefault(uint width = 1280, uint height = 720) => new()
    {
        Position = new Vector3(0f, 1.3f, 3.8f),
        Target = new Vector3(0f, 0.3f, 0f),
        Up = Vector3.UnitY,
        FovYRadians = MathF.PI / 3.5f,
        NearPlane = 0.1f,
        FarPlane = 100.0f,
        ViewportWidth = width,
        ViewportHeight = height
    };

    public void UpdateMatrices(ulong frameIndex, bool enableJitter)
    {
        PreviousViewProjectionMatrix = ViewProjectionMatrix == default
            ? Matrix4x4.Identity
            : ViewProjectionMatrix;

        float aspect = ViewportHeight > 0 ? (float)ViewportWidth / ViewportHeight : 16f / 9f;
        ViewMatrix = Matrix4x4.CreateLookAt(Position, Target, Up);
        ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(FovYRadians, aspect, NearPlane, FarPlane);

        if (enableJitter && ViewportWidth > 0 && ViewportHeight > 0)
        {
            // Halton(2,3) 8-sample sub-pixel jitter for temporal rendering readiness
            uint idx = (uint)(frameIndex & 7);
            float jx = ((idx * 0.5f) % 1.0f - 0.5f) / ViewportWidth;
            float jy = ((idx * 0.333333f) % 1.0f - 0.5f) / ViewportHeight;
            JitterOffset = new Vector2(jx, jy);
            ProjectionMatrix.M31 += jx * 2f;
            ProjectionMatrix.M32 += jy * 2f;
        }
        else
        {
            JitterOffset = Vector2.Zero;
        }

        ViewProjectionMatrix = ViewMatrix * ProjectionMatrix;
        if (PreviousViewProjectionMatrix == Matrix4x4.Identity)
        {
            PreviousViewProjectionMatrix = ViewProjectionMatrix;
        }
    }
}

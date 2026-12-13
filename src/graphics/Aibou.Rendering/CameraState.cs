using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

/// <summary>Represents camera state.</summary>
public struct CameraState
{
    /// <summary>The position.</summary>
    public Vector3 Position;
    /// <summary>The target.</summary>
    public Vector3 Target;
    /// <summary>The up.</summary>
    public Vector3 Up;
    /// <summary>The FOV y radians.</summary>
    public float FovYRadians;
    /// <summary>The near plane.</summary>
    public float NearPlane;
    /// <summary>The far plane.</summary>
    public float FarPlane;
    /// <summary>The viewport width.</summary>
    public uint ViewportWidth;
    /// <summary>The viewport height.</summary>
    public uint ViewportHeight;
    /// <summary>The jitter offset.</summary>
    public Vector2 JitterOffset;

    /// <summary>The view matrix.</summary>
    public Matrix4x4 ViewMatrix;
    /// <summary>The projection matrix.</summary>
    public Matrix4x4 ProjectionMatrix;
    /// <summary>The view projection matrix.</summary>
    public Matrix4x4 ViewProjectionMatrix;
    /// <summary>The previous view projection matrix.</summary>
    public Matrix4x4 PreviousViewProjectionMatrix;

    /// <summary>Creates default.</summary>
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

    /// <summary>Updates matrices.</summary>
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

using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;

namespace Aibou.Rendering;

/// <summary>Stores camera pose, projection parameters, viewport size, and current/previous jittered and unjittered matrices for rendering.</summary>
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
    /// <summary>Optional explicit projection jitter in render pixels, replacing automatic temporal jitter. Null restores normal sampling.</summary>
    public Vector2? ProjectionJitterPixels;
    /// <summary>The previous frame's jitter offset.</summary>
    public Vector2 PreviousJitterOffset;

    /// <summary>The view matrix.</summary>
    public Matrix4x4 ViewMatrix;
    /// <summary>The projection matrix (with sub-pixel jitter applied when enabled).</summary>
    public Matrix4x4 ProjectionMatrix;
    /// <summary>The unjittered projection matrix for motion vectors and depth reconstruction.</summary>
    public Matrix4x4 UnjitteredProjectionMatrix;
    /// <summary>The view projection matrix (with sub-pixel jitter applied when enabled).</summary>
    public Matrix4x4 ViewProjectionMatrix;
    /// <summary>The unjittered view projection matrix.</summary>
    public Matrix4x4 UnjitteredViewProjectionMatrix;
    /// <summary>The previous view projection matrix.</summary>
    public Matrix4x4 PreviousViewProjectionMatrix;
    /// <summary>The previous unjittered view projection matrix.</summary>
    public Matrix4x4 PreviousUnjitteredViewProjectionMatrix;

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
        PreviousUnjitteredViewProjectionMatrix = UnjitteredViewProjectionMatrix == default
            ? Matrix4x4.Identity
            : UnjitteredViewProjectionMatrix;
        PreviousJitterOffset = JitterOffset;

        float aspect = ViewportHeight > 0 ? (float)ViewportWidth / ViewportHeight : 16f / 9f;
        ViewMatrix = Matrix4x4.CreateLookAt(Position, Target, Up);
        UnjitteredProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(FovYRadians, aspect, NearPlane, FarPlane);
        UnjitteredViewProjectionMatrix = ViewMatrix * UnjitteredProjectionMatrix;
        ProjectionMatrix = UnjitteredProjectionMatrix;

        if ((enableJitter || ProjectionJitterPixels.HasValue) && ViewportWidth > 0 && ViewportHeight > 0)
        {
            // Deterministic 16-sample Halton(2,3) sub-pixel jitter for temporal anti-aliasing and upscaling.
            Vector2 pixels = ProjectionJitterPixels ?? CameraMath.ComputeHaltonJitter(frameIndex);
            float jx = pixels.X / ViewportWidth;
            float jy = pixels.Y / ViewportHeight;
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
        if (PreviousUnjitteredViewProjectionMatrix == Matrix4x4.Identity)
        {
            PreviousUnjitteredViewProjectionMatrix = UnjitteredViewProjectionMatrix;
        }
    }

    /// <summary>
    /// Shifts the camera position, target, and current/previous view-projection matrices by <paramref name="localShiftDelta"/> so previous-frame screen projections remain continuous for temporal anti-aliasing and motion blur with zero velocity spikes.
    /// </summary>
    public void ShiftOrigin(Vector3 localShiftDelta)
    {
        if (localShiftDelta == Vector3.Zero)
        {
            return;
        }

        Position += localShiftDelta;
        Target += localShiftDelta;

        if (ViewMatrix != default)
        {
            ViewMatrix = PreMultiplyInverseTranslation(in ViewMatrix, localShiftDelta);
        }
        if (ViewProjectionMatrix != default)
        {
            ViewProjectionMatrix = PreMultiplyInverseTranslation(in ViewProjectionMatrix, localShiftDelta);
        }
        if (UnjitteredViewProjectionMatrix != default)
        {
            UnjitteredViewProjectionMatrix = PreMultiplyInverseTranslation(in UnjitteredViewProjectionMatrix, localShiftDelta);
        }
        if (PreviousViewProjectionMatrix != default)
        {
            PreviousViewProjectionMatrix = PreMultiplyInverseTranslation(in PreviousViewProjectionMatrix, localShiftDelta);
        }
        if (PreviousUnjitteredViewProjectionMatrix != default)
        {
            PreviousUnjitteredViewProjectionMatrix = PreMultiplyInverseTranslation(in PreviousUnjitteredViewProjectionMatrix, localShiftDelta);
        }
    }

    internal static Matrix4x4 PreMultiplyInverseTranslation(in Matrix4x4 m, Vector3 localShiftDelta)
    {
        double dx = -localShiftDelta.X;
        double dy = -localShiftDelta.Y;
        double dz = -localShiftDelta.Z;

        Matrix4x4 result = m;
        result.M41 = (float)(m.M41 + (dx * m.M11) + (dy * m.M21) + (dz * m.M31));
        result.M42 = (float)(m.M42 + (dx * m.M12) + (dy * m.M22) + (dz * m.M32));
        result.M43 = (float)(m.M43 + (dx * m.M13) + (dy * m.M23) + (dz * m.M33));
        result.M44 = (float)(m.M44 + (dx * m.M14) + (dy * m.M24) + (dz * m.M34));
        return result;
    }
}

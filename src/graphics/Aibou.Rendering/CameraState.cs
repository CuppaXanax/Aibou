using System.Numerics;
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
    /// <summary>Optional physical lens; when set, its fitted gate determines perspective vertical field of view.</summary>
    public PhysicalLens? Lens;
    /// <summary>Sensor-fit policy used when <see cref="Lens"/> is set.</summary>
    public PhysicalSensorFit SensorFit;
    /// <summary>Projection model. Defaults to perspective and preserves legacy field-of-view behavior.</summary>
    public CameraProjectionType ProjectionType;
    /// <summary>Optical-axis offset as a fraction of the fitted gate, positive right and up.</summary>
    public Vector2 LensShift;
    /// <summary>Full visible orthographic height in world units.</summary>
    public float OrthographicHeight;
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

    private CameraProjectionType _lastProjectionType;
    private bool _hasProjectionHistory;
    private bool _resetHistoryOnNextUpdate;
    internal bool HistorySeededThisUpdate { get; private set; }

    /// <summary>Creates default.</summary>
    public static CameraState CreateDefault(uint width = 1280, uint height = 720) => new()
    {
        Position = new Vector3(0f, 1.3f, 3.8f),
        Target = new Vector3(0f, 0.3f, 0f),
        Up = Vector3.UnitY,
        FovYRadians = MathF.PI / 3.5f,
        NearPlane = 0.1f,
        FarPlane = 100.0f,
        OrthographicHeight = 10f,
        ViewportWidth = width,
        ViewportHeight = height
    };

    /// <summary>Gets the effective vertical field of view in radians for the current viewport and lens settings.</summary>
    public readonly float GetEffectiveFovYRadians()
    {
        if (ProjectionType == CameraProjectionType.Orthographic)
        {
            throw new InvalidOperationException("An orthographic camera has no perspective field of view.");
        }

        float aspect = ViewportHeight > 0 ? (float)ViewportWidth / ViewportHeight : 16f / 9f;
        double fov = Lens.HasValue
            ? Lens.Value.GetVerticalFieldOfViewRadians(aspect, SensorFit)
            : FovYRadians;
        if (!double.IsFinite(fov) || fov <= 0.0 || fov >= Math.PI)
        {
            throw new InvalidOperationException("Perspective field of view must be finite and strictly between zero and pi radians.");
        }

        return (float)fov;
    }

    /// <summary>
    /// Clears previous-frame camera history. Call for camera cuts and other discontinuous view changes;
    /// the next matrix update seeds previous matrices from the new current matrices.
    /// </summary>
    public void ResetHistory()
    {
        PreviousViewProjectionMatrix = default;
        PreviousUnjitteredViewProjectionMatrix = default;
        PreviousJitterOffset = Vector2.Zero;
        _resetHistoryOnNextUpdate = true;
    }

    /// <summary>Updates matrices.</summary>
    public void UpdateMatrices(ulong frameIndex, bool enableJitter)
    {
        if (!IsFinite(Position) || !IsFinite(Target) || !IsFinite(Up) ||
            Vector3.DistanceSquared(Position, Target) <= 1e-12f || Up.LengthSquared() <= 1e-12f)
        {
            throw new InvalidOperationException("Camera position, target, and up vector must be finite and define a non-degenerate view.");
        }

        bool projectionChanged = _hasProjectionHistory && _lastProjectionType != ProjectionType;
        bool resetHistory = _resetHistoryOnNextUpdate || projectionChanged;
        Matrix4x4 previousViewProjection = ViewProjectionMatrix;
        Matrix4x4 previousUnjitteredViewProjection = UnjitteredViewProjectionMatrix;
        Vector2 previousJitter = JitterOffset;

        float aspect = ViewportHeight > 0 ? (float)ViewportWidth / ViewportHeight : 16f / 9f;
        ViewMatrix = Matrix4x4.CreateLookAt(Position, Target, Up);
        UnjitteredProjectionMatrix = CreateProjectionMatrix(aspect);
        UnjitteredViewProjectionMatrix = ViewMatrix * UnjitteredProjectionMatrix;
        ProjectionMatrix = UnjitteredProjectionMatrix;

        if ((enableJitter || ProjectionJitterPixels.HasValue) && ViewportWidth > 0 && ViewportHeight > 0)
        {
            // Deterministic 16-sample Halton(2,3) sub-pixel jitter for temporal anti-aliasing and upscaling.
            Vector2 pixels = ProjectionJitterPixels ?? CameraMath.ComputeHaltonJitter(frameIndex);
            if (!float.IsFinite(pixels.X) || !float.IsFinite(pixels.Y))
            {
                throw new InvalidOperationException("Projection jitter must be finite.");
            }

            float jx = pixels.X / ViewportWidth;
            float jy = pixels.Y / ViewportHeight;
            JitterOffset = new Vector2(jx, jy);
            if (ProjectionType == CameraProjectionType.Orthographic)
            {
                ProjectionMatrix.M41 -= jx * 2f;
                ProjectionMatrix.M42 -= jy * 2f;
            }
            else
            {
                ProjectionMatrix.M31 += jx * 2f;
                ProjectionMatrix.M32 += jy * 2f;
            }
        }
        else
        {
            JitterOffset = Vector2.Zero;
        }

        ViewProjectionMatrix = ViewMatrix * ProjectionMatrix;
        HistorySeededThisUpdate = resetHistory || previousViewProjection == default;
        PreviousViewProjectionMatrix = HistorySeededThisUpdate
            ? ViewProjectionMatrix
            : previousViewProjection;
        PreviousUnjitteredViewProjectionMatrix = resetHistory || previousUnjitteredViewProjection == default
            ? UnjitteredViewProjectionMatrix
            : previousUnjitteredViewProjection;
        PreviousJitterOffset = resetHistory ? JitterOffset : previousJitter;
        _lastProjectionType = ProjectionType;
        _hasProjectionHistory = true;
        _resetHistoryOnNextUpdate = false;
    }

    internal readonly Matrix4x4 CreateProjectionMatrix(float aspect)
    {
        if (!float.IsFinite(aspect) || aspect <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "Aspect ratio must be finite and positive.");
        }

        if (!float.IsFinite(NearPlane) || !float.IsFinite(FarPlane) || NearPlane <= 0f || FarPlane <= NearPlane)
        {
            throw new InvalidOperationException("Camera near/far planes must be finite, near must be positive, and far must exceed near.");
        }

        if (!float.IsFinite(LensShift.X) || !float.IsFinite(LensShift.Y))
        {
            throw new InvalidOperationException("Lens shift must be finite.");
        }

        Matrix4x4 projection;
        switch (ProjectionType)
        {
            case CameraProjectionType.Perspective:
                float fov = GetEffectiveFovYRadians();
                projection = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, NearPlane, FarPlane);
                projection.M31 = -2f * LensShift.X;
                projection.M32 = -2f * LensShift.Y;
                return projection;

            case CameraProjectionType.Orthographic:
                if (Lens.HasValue)
                {
                    throw new NotSupportedException("A physical lens cannot be combined with orthographic projection.");
                }
                if (!float.IsFinite(OrthographicHeight) || OrthographicHeight <= 0f)
                {
                    throw new InvalidOperationException("Orthographic height must be finite and positive.");
                }

                projection = Matrix4x4.CreateOrthographic(OrthographicHeight * aspect, OrthographicHeight, NearPlane, FarPlane);
                projection.M41 = 2f * LensShift.X;
                projection.M42 = 2f * LensShift.Y;
                return projection;

            default:
                throw new InvalidOperationException($"Unsupported camera projection type: {ProjectionType}.");
        }
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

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

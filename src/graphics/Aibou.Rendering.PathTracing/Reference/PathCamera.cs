using System.Numerics;
using Aibou.Rendering;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Reference;

/// <summary>Generates world-space camera rays for the CPU path tracer.</summary>
public readonly record struct PathCamera(
    CameraState Camera,
    float ApertureRadius = 0f,
    float FocusDistance = 1f,
    Vector3 ShutterTranslation = default)
{
    /// <summary>Optional camera pose at shutter open. Projection and lens settings use <see cref="Camera"/>.</summary>
    public CameraState? PreviousCamera { get; init; }

    /// <summary>Validates the camera pose, projection, lens, and shutter settings.</summary>
    public void Validate()
    {
        if (!IsFinite(Camera.Position) || !IsFinite(Camera.Target) || !IsFinite(Camera.Up))
        {
            throw new ArgumentException("Camera position, target, and up vector must be finite.", nameof(Camera));
        }

        Vector3 forward = Camera.Target - Camera.Position;
        float forwardLengthSquared = forward.LengthSquared();
        float rightLengthSquared = Vector3.Cross(forward, Camera.Up).LengthSquared();
        if (!float.IsFinite(forwardLengthSquared) || forwardLengthSquared <= 1e-12f ||
            !float.IsFinite(rightLengthSquared) || rightLengthSquared <= 1e-12f)
        {
            throw new ArgumentException("Camera position, target, and up vector must define a non-degenerate view.", nameof(Camera));
        }

        if (!float.IsFinite(ApertureRadius) || ApertureRadius < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(ApertureRadius), ApertureRadius, "Aperture radius must be finite and non-negative.");
        }

        if (!float.IsFinite(FocusDistance) || FocusDistance <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(FocusDistance), FocusDistance, "Focus distance must be finite and positive.");
        }

        if (!IsFinite(ShutterTranslation))
        {
            throw new ArgumentOutOfRangeException(nameof(ShutterTranslation), ShutterTranslation, "Shutter translation must be finite.");
        }

        if (ApertureRadius > 0f && Camera.ProjectionType == CameraProjectionType.Orthographic)
        {
            throw new ArgumentException("Aperture sampling requires a perspective camera.", nameof(ApertureRadius));
        }

        float aspect = Camera.ViewportHeight > 0
            ? (float)Camera.ViewportWidth / Camera.ViewportHeight
            : 16f / 9f;
        _ = Camera.CreateProjectionMatrix(aspect);
        if (PreviousCamera is { } previous)
        {
            ValidatePose(previous);
            if (previous.ProjectionType != Camera.ProjectionType)
            {
                throw new ArgumentException("The shutter-open and shutter-close cameras must use the same projection type.", nameof(PreviousCamera));
            }
        }
    }

    /// <summary>
    /// Generates a ray for a pixel and normalized sub-pixel, lens, and shutter samples.
    /// Pixel coordinates use a top-left origin; jitter and lens coordinates are in [0, 1), and time is in [0, 1].
    /// </summary>
    public RaySegment Generate(
        int x,
        int y,
        int width,
        int height,
        float jitterX,
        float jitterY,
        float lensU,
        float lensV,
        float time)
    {
        return Prepare(width, height).Generate(x, y, jitterX, jitterY, lensU, lensV, time);
    }

    internal Prepared Prepare(int width, int height)
    {
        Validate();
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(width <= 0 ? nameof(width) : nameof(height), "Image dimensions must be positive.");
        }

        CameraState camera = Camera;
        camera.ViewportWidth = (uint)width;
        camera.ViewportHeight = (uint)height;
        Matrix4x4 projection = camera.CreateProjectionMatrix((float)width / height);
        if (!Matrix4x4.Invert(projection, out Matrix4x4 inverseProjection))
        {
            throw new InvalidOperationException("Camera projection matrix is not invertible.");
        }

        Vector3 forward = Vector3.Normalize(Camera.Target - Camera.Position);
        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Camera.Up));
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
        CameraState previousCamera = PreviousCamera ?? Camera;
        Vector3 previousForward = Vector3.Normalize(previousCamera.Target - previousCamera.Position);
        Vector3 previousRight = Vector3.Normalize(Vector3.Cross(previousForward, previousCamera.Up));
        Vector3 previousUp = Vector3.Normalize(Vector3.Cross(previousRight, previousForward));
        return new Prepared(
            width,
            height,
            inverseProjection,
            Camera.Position,
            previousCamera.Position,
            forward,
            right,
            up,
            previousForward,
            previousRight,
            previousUp,
            Camera.NearPlane,
            Camera.FarPlane,
            ApertureRadius,
            FocusDistance,
            ShutterTranslation,
            Camera.ProjectionType == CameraProjectionType.Orthographic);
    }

    internal readonly struct Prepared
    {
        private readonly int _width;
        private readonly int _height;
        private readonly Matrix4x4 _inverseProjection;
        private readonly Vector3 _position;
        private readonly Vector3 _previousPosition;
        private readonly Vector3 _forward;
        private readonly Vector3 _right;
        private readonly Vector3 _up;
        private readonly Vector3 _previousForward;
        private readonly Vector3 _previousRight;
        private readonly Vector3 _previousUp;
        private readonly float _nearPlane;
        private readonly float _farPlane;
        private readonly float _apertureRadius;
        private readonly float _focusDistance;
        private readonly Vector3 _shutterTranslation;
        private readonly bool _orthographic;

        internal Prepared(
            int width,
            int height,
            Matrix4x4 inverseProjection,
            Vector3 position,
            Vector3 previousPosition,
            Vector3 forward,
            Vector3 right,
            Vector3 up,
            Vector3 previousForward,
            Vector3 previousRight,
            Vector3 previousUp,
            float nearPlane,
            float farPlane,
            float apertureRadius,
            float focusDistance,
            Vector3 shutterTranslation,
            bool orthographic)
        {
            _width = width;
            _height = height;
            _inverseProjection = inverseProjection;
            _position = position;
            _previousPosition = previousPosition;
            _forward = forward;
            _right = right;
            _up = up;
            _previousForward = previousForward;
            _previousRight = previousRight;
            _previousUp = previousUp;
            _nearPlane = nearPlane;
            _farPlane = farPlane;
            _apertureRadius = apertureRadius;
            _focusDistance = focusDistance;
            _shutterTranslation = shutterTranslation;
            _orthographic = orthographic;
        }

        internal RaySegment Generate(
            int x,
            int y,
            float jitterX,
            float jitterY,
            float lensU,
            float lensV,
            float time)
        {
            if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
            {
                throw new ArgumentOutOfRangeException(x < 0 || x >= _width ? nameof(x) : nameof(y), "Pixel coordinates must be within the image.");
            }

            ValidateSample(jitterX, nameof(jitterX));
            ValidateSample(jitterY, nameof(jitterY));
            ValidateSample(lensU, nameof(lensU));
            ValidateSample(lensV, nameof(lensV));
            if (!float.IsFinite(time) || time < 0f || time > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(time), time, "Shutter time must be finite and in [0, 1].");
            }

            float ndcX = 2f * ((x + jitterX) / _width) - 1f;
            float ndcY = 1f - 2f * ((y + jitterY) / _height);
            Vector4 view = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), _inverseProjection);
            Vector3 viewPoint = new(view.X / view.W, view.Y / view.W, view.Z / view.W);
            Vector3 cameraPosition = Vector3.Lerp(_previousPosition, _position, time) + _shutterTranslation * time;
            Vector3 forward = Vector3.Normalize(Vector3.Lerp(_previousForward, _forward, time));
            Vector3 right = Vector3.Normalize(Vector3.Lerp(_previousRight, _right, time));
            Vector3 up = Vector3.Normalize(Vector3.Lerp(_previousUp, _up, time));

            Vector3 origin;
            Vector3 direction;
            if (_orthographic)
            {
                origin = cameraPosition + right * viewPoint.X + up * viewPoint.Y;
                direction = forward;
            }
            else
            {
                Vector3 pinholeDirection = Vector3.Normalize(
                    right * viewPoint.X + up * viewPoint.Y - forward * viewPoint.Z);
                float lensX = 0f;
                float lensY = 0f;
                if (_apertureRadius > 0f)
                {
                    ConcentricDisk(lensU, lensV, out lensX, out lensY);
                    lensX *= _apertureRadius;
                    lensY *= _apertureRadius;
                }

                origin = cameraPosition + right * lensX + up * lensY;
                float forwardCosine = Vector3.Dot(pinholeDirection, forward);
                Vector3 focalPoint = cameraPosition +
                    pinholeDirection * (_focusDistance / forwardCosine);
                direction = Vector3.Normalize(focalPoint - origin);
            }

            float depthCosine = Vector3.Dot(direction, forward);
            if (!(depthCosine > 0f) || !float.IsFinite(depthCosine))
            {
                throw new InvalidOperationException("Generated camera ray has an invalid depth interval.");
            }

            float minDistance = _nearPlane / depthCosine;
            float maxDistance = _farPlane / depthCosine;
            if (!float.IsFinite(minDistance) || !float.IsFinite(maxDistance))
            {
                throw new InvalidOperationException("Generated camera ray has an invalid depth interval.");
            }

            return new RaySegment(origin, direction, minDistance, maxDistance);
        }
    }

    /// <summary>Returns a stable fingerprint of every camera and lens setting that can affect generated rays.</summary>
    internal ulong Fingerprint()
    {
        ulong hash = 14695981039346656037UL;
        Add(ref hash, Camera.Position);
        Add(ref hash, Camera.Target);
        Add(ref hash, Camera.Up);
        Add(ref hash, Camera.FovYRadians);
        Add(ref hash, Camera.Lens.HasValue ? 1u : 0u);
        if (Camera.Lens is { } lens)
        {
            Add(ref hash, unchecked((ulong)BitConverter.DoubleToInt64Bits(lens.FocalLengthMillimeters)));
            Add(ref hash, unchecked((ulong)BitConverter.DoubleToInt64Bits(lens.SensorWidthMillimeters)));
            Add(ref hash, unchecked((ulong)BitConverter.DoubleToInt64Bits(lens.SensorHeightMillimeters)));
        }
        Add(ref hash, (uint)Camera.SensorFit);
        Add(ref hash, (uint)Camera.ProjectionType);
        Add(ref hash, Camera.LensShift.X);
        Add(ref hash, Camera.LensShift.Y);
        Add(ref hash, Camera.OrthographicHeight);
        Add(ref hash, Camera.NearPlane);
        Add(ref hash, Camera.FarPlane);
        Add(ref hash, Camera.ViewportWidth);
        Add(ref hash, Camera.ViewportHeight);
        Add(ref hash, ApertureRadius);
        Add(ref hash, FocusDistance);
        Add(ref hash, ShutterTranslation);
        if (PreviousCamera is { } previous)
        {
            Add(ref hash, previous.Position);
            Add(ref hash, previous.Target);
            Add(ref hash, previous.Up);
        }
        return hash;
    }

    private static void ValidatePose(CameraState camera)
    {
        if (!IsFinite(camera.Position) || !IsFinite(camera.Target) || !IsFinite(camera.Up) ||
            (camera.Target - camera.Position).LengthSquared() <= 1e-12f ||
            Vector3.Cross(camera.Target - camera.Position, camera.Up).LengthSquared() <= 1e-12f)
        {
            throw new ArgumentException("The shutter-open camera pose must be finite and non-degenerate.", nameof(camera));
        }
    }

    private static void ValidateSample(float sample, string parameterName)
    {
        if (!float.IsFinite(sample) || sample < 0f || sample >= 1f)
        {
            throw new ArgumentOutOfRangeException(parameterName, sample, "Sample coordinates must be finite and in [0, 1).");
        }
    }

    private static void ConcentricDisk(float u, float v, out float x, out float y)
    {
        float a = 2f * u - 1f;
        float b = 2f * v - 1f;
        if (a == 0f && b == 0f)
        {
            x = 0f;
            y = 0f;
            return;
        }

        float radius;
        float theta;
        if (MathF.Abs(a) > MathF.Abs(b))
        {
            radius = a;
            theta = (MathF.PI / 4f) * (b / a);
        }
        else
        {
            radius = b;
            theta = (MathF.PI / 2f) - (MathF.PI / 4f) * (a / b);
        }

        x = radius * MathF.Cos(theta);
        y = radius * MathF.Sin(theta);
    }

    private static void Add(ref ulong hash, Vector3 value)
    {
        Add(ref hash, value.X);
        Add(ref hash, value.Y);
        Add(ref hash, value.Z);
    }

    private static void Add(ref ulong hash, float value) =>
        Add(ref hash, unchecked((uint)BitConverter.SingleToInt32Bits(value)));

    private static void Add(ref ulong hash, uint value)
    {
        for (int shift = 0; shift < 32; shift += 8)
        {
            hash = unchecked((hash ^ (byte)(value >> shift)) * 1099511628211UL);
        }
    }

    private static void Add(ref ulong hash, ulong value)
    {
        for (int shift = 0; shift < 64; shift += 8)
        {
            hash = unchecked((hash ^ (byte)(value >> shift)) * 1099511628211UL);
        }
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}

using System.Numerics;

namespace Aibou.Cinematics.Animation;

/// <summary>Physical filmback and lens settings for an engine-independent camera pose.</summary>
public readonly struct CameraLens
{
    /// <summary>Creates the default full-frame lens.</summary>
    public CameraLens()
        : this(36f, 24f, 50f, 2.8f, 10f, Vector2.Zero)
    {
    }

    /// <summary>Creates a lens with sensor dimensions, focal length, aperture, focus distance and normalized shift.</summary>
    public CameraLens(float sensorWidthMillimeters, float sensorHeightMillimeters, float focalLengthMillimeters,
        float apertureFNumber, float focusDistanceMeters, Vector2 lensShift)
    {
        SensorWidthMillimeters = sensorWidthMillimeters;
        SensorHeightMillimeters = sensorHeightMillimeters;
        FocalLengthMillimeters = focalLengthMillimeters;
        ApertureFNumber = apertureFNumber;
        FocusDistanceMeters = focusDistanceMeters;
        LensShift = lensShift;
    }

    /// <summary>Gets the horizontal sensor dimension in millimeters.</summary>
    public float SensorWidthMillimeters { get; }
    /// <summary>Gets the vertical sensor dimension in millimeters.</summary>
    public float SensorHeightMillimeters { get; }
    /// <summary>Gets the focal length in millimeters.</summary>
    public float FocalLengthMillimeters { get; }
    /// <summary>Gets the f-number.</summary>
    public float ApertureFNumber { get; }
    /// <summary>Gets the focus distance in meters.</summary>
    public float FocusDistanceMeters { get; }
    /// <summary>Gets the normalized horizontal and vertical lens shift.</summary>
    public Vector2 LensShift { get; }

    /// <summary>Gets the derived vertical field of view in degrees.</summary>
    public float VerticalFieldOfView =>
        2f * MathF.Atan(SensorHeightMillimeters / (2f * FocalLengthMillimeters)) * (180f / MathF.PI);

    /// <summary>Creates a 36-by-24-mm lens with the requested vertical field of view.</summary>
    public static CameraLens FromVerticalFieldOfView(float fieldOfViewDegrees, float apertureFNumber = 2.8f,
        float focusDistanceMeters = 10f, Vector2 lensShift = default)
    {
        if (!float.IsFinite(fieldOfViewDegrees) || fieldOfViewDegrees is <= 0f or >= 180f)
        {
            throw new ArgumentOutOfRangeException(nameof(fieldOfViewDegrees));
        }
        float focalLength = 24f / (2f * MathF.Tan(fieldOfViewDegrees * (MathF.PI / 360f)));
        return new CameraLens(36f, 24f, focalLength, apertureFNumber, focusDistanceMeters, lensShift).Validate();
    }

    /// <summary>Validates all physical and optical values.</summary>
    public CameraLens Validate()
    {
        if (!float.IsFinite(SensorWidthMillimeters) || SensorWidthMillimeters <= 0f ||
            !float.IsFinite(SensorHeightMillimeters) || SensorHeightMillimeters <= 0f ||
            !float.IsFinite(FocalLengthMillimeters) || FocalLengthMillimeters <= 0f ||
            !float.IsFinite(ApertureFNumber) || ApertureFNumber <= 0f ||
            !float.IsFinite(FocusDistanceMeters) || FocusDistanceMeters <= 0f ||
            !float.IsFinite(LensShift.X) || !float.IsFinite(LensShift.Y) ||
            !float.IsFinite(VerticalFieldOfView) || VerticalFieldOfView is <= 0f or >= 180f)
        {
            throw new ArgumentOutOfRangeException(nameof(CameraLens), "Camera lens values must be finite and positive.");
        }

        return this;
    }
}

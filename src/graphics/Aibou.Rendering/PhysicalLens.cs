using Aibou.Core.Time;

namespace Aibou.Rendering;

/// <summary>Physical focal length and sensor dimensions used to derive a perspective camera field of view.</summary>
public readonly record struct PhysicalLens
{
    /// <summary>Creates a physical lens.</summary>
    /// <param name="focalLengthMillimeters">Focal length in millimetres.</param>
    /// <param name="sensorWidthMillimeters">Sensor width in millimetres.</param>
    /// <param name="sensorHeightMillimeters">Sensor height in millimetres.</param>
    public PhysicalLens(double focalLengthMillimeters, double sensorWidthMillimeters, double sensorHeightMillimeters)
    {
        ValidatePositiveFinite(focalLengthMillimeters, nameof(focalLengthMillimeters));
        ValidatePositiveFinite(sensorWidthMillimeters, nameof(sensorWidthMillimeters));
        ValidatePositiveFinite(sensorHeightMillimeters, nameof(sensorHeightMillimeters));

        FocalLengthMillimeters = focalLengthMillimeters;
        SensorWidthMillimeters = sensorWidthMillimeters;
        SensorHeightMillimeters = sensorHeightMillimeters;
    }

    /// <summary>Gets focal length in millimetres.</summary>
    public double FocalLengthMillimeters { get; }

    /// <summary>Gets sensor width in millimetres.</summary>
    public double SensorWidthMillimeters { get; }

    /// <summary>Gets sensor height in millimetres.</summary>
    public double SensorHeightMillimeters { get; }

    /// <summary>Fits the physical sensor to an output aspect ratio.</summary>
    public PhysicalGate FitGate(double outputAspectRatio, PhysicalSensorFit sensorFit = PhysicalSensorFit.Vertical)
    {
        ValidateInitialized();
        ValidatePositiveFinite(outputAspectRatio, nameof(outputAspectRatio));

        PhysicalGate gate = sensorFit switch
        {
            PhysicalSensorFit.Vertical => new PhysicalGate(SensorHeightMillimeters * outputAspectRatio, SensorHeightMillimeters),
            PhysicalSensorFit.Horizontal => new PhysicalGate(SensorWidthMillimeters, SensorWidthMillimeters / outputAspectRatio),
            _ => throw new ArgumentOutOfRangeException(nameof(sensorFit), sensorFit, "Unsupported sensor-fit policy.")
        };
        ValidatePositiveFinite(gate.WidthMillimeters, nameof(outputAspectRatio));
        ValidatePositiveFinite(gate.HeightMillimeters, nameof(outputAspectRatio));
        return gate;
    }

    /// <summary>Gets vertical field of view in radians for the fitted gate.</summary>
    public double GetVerticalFieldOfViewRadians(
        double outputAspectRatio,
        PhysicalSensorFit sensorFit = PhysicalSensorFit.Vertical)
    {
        PhysicalGate gate = FitGate(outputAspectRatio, sensorFit);
        double fov = 2.0 * Math.Atan(gate.HeightMillimeters / (2.0 * FocalLengthMillimeters));
        if (!double.IsFinite(fov) || fov <= 0.0 || fov >= Math.PI)
        {
            throw new ArgumentOutOfRangeException(nameof(outputAspectRatio), "The resulting vertical field of view is outside its valid domain.");
        }

        return fov;
    }

    /// <summary>Converts a shutter duration in seconds to frames at an exact rational frame rate.</summary>
    public static double ShutterDurationToFrames(double durationSeconds, FrameRate frameRate)
    {
        if (!double.IsFinite(durationSeconds) || durationSeconds < 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), durationSeconds, "Shutter duration must be finite and non-negative.");
        }

        if (frameRate.Numerator <= 0 || frameRate.Denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameRate), frameRate, "Frame rate must be initialized and positive.");
        }

        double frames = durationSeconds * frameRate.Numerator / frameRate.Denominator;
        if (!double.IsFinite(frames))
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), durationSeconds, "The shutter duration in frames must be finite.");
        }

        return frames;
    }

    private void ValidateInitialized()
    {
        ValidatePositiveFinite(FocalLengthMillimeters, nameof(FocalLengthMillimeters));
        ValidatePositiveFinite(SensorWidthMillimeters, nameof(SensorWidthMillimeters));
        ValidatePositiveFinite(SensorHeightMillimeters, nameof(SensorHeightMillimeters));
    }

    private static void ValidatePositiveFinite(double value, string parameterName)
    {
        if (!double.IsFinite(value) || value <= 0.0)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Value must be finite and positive.");
        }
    }
}

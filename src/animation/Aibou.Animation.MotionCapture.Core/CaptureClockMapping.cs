using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Maps one device clock into a take's session timebase.</summary>
public readonly record struct CaptureClockMapping
{
    /// <summary>Creates a device-to-session clock mapping.</summary>
    public CaptureClockMapping(string streamId, long deviceOriginTicks, FrameRate deviceRate, long sessionOriginTicks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        if (deviceRate.Numerator <= 0)
        {
            throw new ArgumentException("The device rate must be initialized.", nameof(deviceRate));
        }

        StreamId = streamId;
        DeviceOriginTicks = deviceOriginTicks;
        DeviceRate = deviceRate;
        SessionOriginTicks = sessionOriginTicks;
    }

    /// <summary>Gets the stable source stream identifier.</summary>
    public string StreamId { get; }
    /// <summary>Gets the source tick at the session origin.</summary>
    public long DeviceOriginTicks { get; }
    /// <summary>Gets the source device tick rate.</summary>
    public FrameRate DeviceRate { get; }
    /// <summary>Gets the session tick at the device origin.</summary>
    public long SessionOriginTicks { get; }

    /// <summary>Converts an absolute device tick boundary into session ticks.</summary>
    public long ToSessionTicks(long deviceTicks, FrameRate sessionRate) =>
        checked(SessionOriginTicks + DeviceRate.ConvertFloor(checked(deviceTicks - DeviceOriginTicks), sessionRate));
}

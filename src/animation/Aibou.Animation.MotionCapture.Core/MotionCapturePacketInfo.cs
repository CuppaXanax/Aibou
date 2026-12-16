using System.Numerics;

namespace Aibou.Animation.MotionCapture;

/// <summary>Metadata for one borrowed, allocation-free VMC capture packet.</summary>
public readonly record struct MotionCapturePacketInfo(
    string ActorId,
    string StreamId,
    long TimestampTicks,
    int StreamOrder,
    long SourceOrdinal,
    Vector3 RootPosition,
    Quaternion RootRotation);

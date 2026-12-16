namespace Aibou.Animation.MotionCapture;

/// <summary>Consumes packet data borrowed from a live capture slot; do not retain spans or re-enter its buffer.</summary>
public delegate void BorrowedMotionCapturePacketHandler(
    MotionCapturePacketInfo info,
    ReadOnlySpan<byte> nameBytes,
    ReadOnlySpan<VmcPoseSample> samples);

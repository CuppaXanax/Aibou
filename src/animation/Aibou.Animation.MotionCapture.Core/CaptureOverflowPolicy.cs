namespace Aibou.Animation.MotionCapture;

/// <summary>Defines behavior when a live capture ring reaches capacity.</summary>
public enum CaptureOverflowPolicy
{
    /// <summary>Reject the new frame. Suitable for offline producers that can retry.</summary>
    RejectNewest,
    /// <summary>Discard the oldest queued frame and retain the new live frame.</summary>
    DropOldest
}

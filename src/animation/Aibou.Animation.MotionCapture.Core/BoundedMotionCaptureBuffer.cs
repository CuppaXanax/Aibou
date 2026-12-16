namespace Aibou.Animation.MotionCapture;

/// <summary>A bounded, thread-safe pose queue with explicit overflow accounting.</summary>
public sealed class BoundedMotionCaptureBuffer
{
    private readonly MotionCaptureFrame?[] _frames;
    private readonly CaptureOverflowPolicy _overflowPolicy;
    private readonly object _gate = new();
    private int _readIndex;
    private int _writeIndex;
    private int _count;
    private long _droppedCount;
    private long _generation;

    /// <summary>Creates a fixed-capacity buffer.</summary>
    public BoundedMotionCaptureBuffer(int capacity, CaptureOverflowPolicy overflowPolicy)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, MotionCaptureTake.MaximumFrames, nameof(capacity));

        if (!Enum.IsDefined(overflowPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(overflowPolicy));
        }

        _frames = new MotionCaptureFrame[capacity];
        _overflowPolicy = overflowPolicy;
    }

    /// <summary>Gets the fixed queue capacity.</summary>
    public int Capacity => _frames.Length;
    /// <summary>Gets the number of queued frames.</summary>
    public int Count { get { lock (_gate) { return _count; } } }
    /// <summary>Gets cumulative live frames dropped due to overflow.</summary>
    public long DroppedCount => Interlocked.Read(ref _droppedCount);
    /// <summary>Gets the generation, incremented whenever queued stale frames are flushed.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Queues a frame or reports explicit saturation according to the configured policy.</summary>
    public bool TryWrite(MotionCaptureFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        lock (_gate)
        {
            if (_count == _frames.Length)
            {
                if (_overflowPolicy == CaptureOverflowPolicy.RejectNewest)
                {
                    return false;
                }

                _frames[_readIndex] = null;
                _readIndex = (_readIndex + 1) % _frames.Length;
                _count--;
                Interlocked.Increment(ref _droppedCount);
            }

            _frames[_writeIndex] = frame;
            _writeIndex = (_writeIndex + 1) % _frames.Length;
            _count++;
            return true;
        }
    }

    /// <summary>Dequeues the oldest frame without allocating.</summary>
    public bool TryRead(out MotionCaptureFrame? frame)
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                frame = null;
                return false;
            }

            frame = _frames[_readIndex];
            _frames[_readIndex] = null;
            _readIndex = (_readIndex + 1) % _frames.Length;
            _count--;
            return true;
        }
    }

    /// <summary>Discards queued frames after a seek or source discontinuity.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            Array.Clear(_frames);
            _readIndex = 0;
            _writeIndex = 0;
            _count = 0;
            Interlocked.Increment(ref _generation);
        }
    }
}

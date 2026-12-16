using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Receives VMC OSC datagrams into a bounded, thread-safe pose buffer.</summary>
public sealed class UdpMotionCaptureReceiver : IAsyncDisposable
{
    private const int MaximumDatagramBytes = 65_507;
    private readonly IPEndPoint _localEndPoint;
    private readonly string _actorId;
    private readonly string _streamId;
    private readonly int _streamOrder;
    private readonly CaptureClockMapping _clockMapping;
    private readonly FrameRate _sessionTimebase;
    private readonly Func<long> _deviceClock;
    private readonly byte[] _packetBuffer = new byte[MaximumDatagramBytes];
    private readonly VmcPoseSample[] _samples;
    private readonly object _gate = new();
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Socket? _socket;
    private IPEndPoint? _boundEndPoint;
    private bool _started;
    private bool _disposed;
    private long _sourceOrdinal = -1;
    private long _receivedDatagrams;
    private long _malformedDatagrams;
    private long _ignoredDatagrams;
    private long _rejectedFrames;
    private Vector3 _rootPosition;
    private Quaternion _rootRotation = Quaternion.Identity;

    /// <summary>Creates a live receiver. The supplied device clock must use the mapping's device rate.</summary>
    public UdpMotionCaptureReceiver(
        IPEndPoint localEndPoint,
        string actorId,
        string streamId,
        int streamOrder,
        CaptureClockMapping clockMapping,
        FrameRate sessionTimebase,
        int bufferCapacity,
        FrameRate nominalCaptureRate,
        Func<long>? deviceClock = null,
        CaptureOverflowPolicy overflowPolicy = CaptureOverflowPolicy.DropOldest,
        int maximumSamplesPerDatagram = 256,
        int maximumNameBytesPerDatagram = 8192)
    {
        ArgumentNullException.ThrowIfNull(localEndPoint);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        ArgumentOutOfRangeException.ThrowIfNegative(streamOrder);
        if (!StringComparer.Ordinal.Equals(clockMapping.StreamId, streamId) || clockMapping.DeviceRate.Numerator <= 0)
        {
            throw new ArgumentException("The clock mapping must be initialized and match the stream.", nameof(clockMapping));
        }

        if (sessionTimebase.Numerator <= 0)
        {
            throw new ArgumentException("The session timebase must be initialized.", nameof(sessionTimebase));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumSamplesPerDatagram);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            maximumSamplesPerDatagram,
            MotionCaptureTake.MaximumBonesPerFrame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumNameBytesPerDatagram);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maximumNameBytesPerDatagram, MaximumDatagramBytes);

        _localEndPoint = new IPEndPoint(localEndPoint.Address, localEndPoint.Port);
        _actorId = actorId;
        _streamId = streamId;
        _streamOrder = streamOrder;
        _clockMapping = clockMapping;
        _sessionTimebase = sessionTimebase;
        if (deviceClock is null)
        {
            int stopwatchRate = checked((int)Stopwatch.Frequency);
            if (clockMapping.DeviceRate != new FrameRate(stopwatchRate))
            {
                throw new ArgumentException("The default device clock uses Stopwatch.Frequency; provide a matching mapping or clock.", nameof(clockMapping));
            }

            _deviceClock = Stopwatch.GetTimestamp;
        }
        else
        {
            _deviceClock = deviceClock;
        }

        _samples = new VmcPoseSample[maximumSamplesPerDatagram];
        Buffer = new BoundedMotionCaptureBuffer(
            bufferCapacity,
            overflowPolicy,
            maximumSamplesPerDatagram,
            maximumNameBytesPerDatagram);
        Diagnostics = new CaptureTimingDiagnostics(sessionTimebase, nominalCaptureRate);
    }

    /// <summary>Gets the bounded live buffer. Borrow spans with TryReadBorrowed; TryRead materializes snapshots.</summary>
    public BoundedMotionCaptureBuffer Buffer { get; }
    /// <summary>Gets timestamp jitter and reorder diagnostics.</summary>
    public CaptureTimingDiagnostics Diagnostics { get; }
    /// <summary>Gets the bound endpoint after receiving has started.</summary>
    public IPEndPoint? BoundEndPoint
    {
        get
        {
            lock (_gate)
            {
                return _boundEndPoint is null
                    ? null
                    : new IPEndPoint(_boundEndPoint.Address, _boundEndPoint.Port);
            }
        }
    }
    /// <summary>Gets the number of received UDP datagrams.</summary>
    public long ReceivedDatagramCount => Interlocked.Read(ref _receivedDatagrams);
    /// <summary>Gets the number of malformed or over-capacity datagrams.</summary>
    public long MalformedDatagramCount => Interlocked.Read(ref _malformedDatagrams);
    /// <summary>Gets the number of valid datagrams containing no supported pose samples.</summary>
    public long IgnoredDatagramCount => Interlocked.Read(ref _ignoredDatagrams);
    /// <summary>Gets the number of frames rejected by a full RejectNewest buffer.</summary>
    public long RejectedFrameCount => Interlocked.Read(ref _rejectedFrames);

    /// <summary>Runs until cancellation or disposal, decoding datagrams into preallocated bounded slots.</summary>
    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("UDP socket capture is unavailable in browsers; use a host relay or WebRTC provider.");
        }

        Socket socket;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                throw new InvalidOperationException("The receiver can only be started once.");
            }

            socket = new Socket(_localEndPoint.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(_localEndPoint);
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            _started = true;
            _socket = socket;
            _boundEndPoint = (IPEndPoint)socket.LocalEndPoint!;
        }

        try
        {
            return Task.Run(
                () => ReceiveLoop(socket, cancellationToken),
                CancellationToken.None);
        }
        catch
        {
            lock (_gate)
            {
                _socket = null;
                _boundEndPoint = null;
            }

            socket.Dispose();
            _stopped.TrySetResult();
            throw;
        }
    }

    private void ReceiveLoop(Socket socket, CancellationToken cancellationToken)
    {
        SocketAddress remoteAddress = (_localEndPoint.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPEndPoint(IPAddress.IPv6Any, 0)
            : new IPEndPoint(IPAddress.Any, 0)).Serialize();

        try
        {
            using CancellationTokenRegistration registration = cancellationToken.Register(
                static state => ((Socket)state!).Dispose(),
                socket);
            while (!cancellationToken.IsCancellationRequested)
            {
                int receivedBytes;
                try
                {
                    receivedBytes = socket.ReceiveFrom(
                        _packetBuffer.AsSpan(),
                        SocketFlags.None,
                        remoteAddress);
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposed))
                {
                    break;
                }
                catch (SocketException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposed))
                {
                    break;
                }

                Interlocked.Increment(ref _receivedDatagrams);
                if (!ProcessDatagram(_packetBuffer.AsSpan(0, receivedBytes)))
                {
                    Interlocked.Increment(ref _malformedDatagrams);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _socket = null;
                _boundEndPoint = null;
            }

            socket.Dispose();
            _stopped.TrySetResult();
        }
    }

    /// <summary>Stops a running receive loop and releases its socket.</summary>
    public ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return new ValueTask(_stopped.Task);
            }

            _disposed = true;
            _socket?.Dispose();
            _socket = null;
            _boundEndPoint = null;
            if (!_started)
            {
                _stopped.TrySetResult();
            }
        }

        return new ValueTask(_stopped.Task);
    }

    private bool ProcessDatagram(ReadOnlySpan<byte> packet)
    {
        if (!OscVmcDecoder.TryDecode(packet, _samples, out int sampleCount))
        {
            return false;
        }

        if (sampleCount == 0)
        {
            Interlocked.Increment(ref _ignoredDatagrams);
            return true;
        }

        Vector3 rootPosition = _rootPosition;
        Quaternion rootRotation = _rootRotation;
        int sampleWriteCount = 0;
        for (int i = 0; i < sampleCount; i++)
        {
            VmcPoseSample sample = _samples[i];
            if (sample.Kind == VmcPoseKind.Root)
            {
                rootPosition = sample.Position;
                rootRotation = sample.Rotation;
            }
            else if (sample.Kind is VmcPoseKind.Bone or VmcPoseKind.Blend)
            {
                ReadOnlySpan<byte> name = sample.GetNameBytes(packet);
                int existing = FindSample(_samples.AsSpan(0, sampleWriteCount), packet, sample.Kind, name);
                if (existing >= 0)
                {
                    _samples[existing] = sample;
                }
                else if (sampleWriteCount < _samples.Length)
                {
                    _samples[sampleWriteCount++] = sample;
                }
                else
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        long sessionTicks;
        long ordinal;
        try
        {
            sessionTicks = _clockMapping.ToSessionTicks(_deviceClock(), _sessionTimebase);
            ordinal = checked(_sourceOrdinal + 1);
        }
        catch (OverflowException)
        {
            return false;
        }

        var info = new MotionCapturePacketInfo(
            _actorId,
            _streamId,
            sessionTicks,
            _streamOrder,
            ordinal,
            rootPosition,
            rootRotation);
        RawCaptureWriteResult result = Buffer.TryWriteRaw(packet, _samples.AsSpan(0, sampleWriteCount), info);
        if (result == RawCaptureWriteResult.Invalid)
        {
            return false;
        }

        _sourceOrdinal = ordinal;
        _rootPosition = rootPosition;
        _rootRotation = rootRotation;
        Diagnostics.Record(sessionTicks);
        if (result == RawCaptureWriteResult.Rejected)
        {
            Interlocked.Increment(ref _rejectedFrames);
        }

        return true;
    }

    private static int FindSample(
        ReadOnlySpan<VmcPoseSample> samples,
        ReadOnlySpan<byte> packet,
        VmcPoseKind kind,
        ReadOnlySpan<byte> name)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            if (samples[i].Kind == kind && samples[i].GetNameBytes(packet).SequenceEqual(name))
            {
                return i;
            }
        }

        return -1;
    }

}

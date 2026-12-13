namespace Aibou.Networking;

/// <summary>
/// Tracks NTP-style round-trip time (RTT), jitter, and server-tick offset via EWMA filtering, and computes a gentle client time-dilation factor (<c>[-5%, +5%]</c> by default) so client inputs arrive just ahead of the server's consumption tick even under jitter.
/// </summary>
public sealed class NetTimeSync
{
    private const double RttAlpha = 0.125;
    private const double JitterAlpha = 0.25;
    private const double OffsetAlpha = 0.125;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetTimeSync"/> class.
    /// </summary>
    /// <param name="targetLeadTicks">The desired server-side input buffer lead in ticks. Defaults to 2.</param>
    /// <param name="maxDilation">The maximum fractional clock speed adjustment (e.g., 0.05 for ±5%). Defaults to 0.05.</param>
    public NetTimeSync(int targetLeadTicks = 2, float maxDilation = 0.05f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(targetLeadTicks);
        if (maxDilation < 0f || maxDilation > 0.25f || !float.IsFinite(maxDilation))
        {
            throw new ArgumentOutOfRangeException(nameof(maxDilation), "maxDilation must be in [0, 0.25].");
        }

        TargetLeadTicks = targetLeadTicks;
        MaxDilation = maxDilation;
        TimeDilationFactor = 1.0f;
    }

    /// <summary>
    /// Gets or sets the target server-side input buffer lead in ticks.
    /// </summary>
    public int TargetLeadTicks { get; set; }

    /// <summary>
    /// Gets the maximum fractional time dilation (±<see cref="MaxDilation"/>).
    /// </summary>
    public float MaxDilation { get; }

    /// <summary>
    /// Gets the exponentially smoothed round-trip time in seconds.
    /// </summary>
    public double SmoothedRttSeconds { get; private set; }

    /// <summary>
    /// Gets the exponentially smoothed RTT jitter in seconds.
    /// </summary>
    public double JitterSeconds { get; private set; }

    /// <summary>
    /// Gets the smoothed server-minus-client tick offset (<c>estimatedServerTick - localTick</c>).
    /// </summary>
    public double EstimatedServerTickOffset { get; private set; }

    /// <summary>
    /// Gets the current client clock speed multiplier clamped to <c>[1 - MaxDilation, 1 + MaxDilation]</c>.
    /// </summary>
    public float TimeDilationFactor { get; private set; }

    /// <summary>
    /// Gets the total number of RTT/sync samples recorded.
    /// </summary>
    public int SampleCount { get; private set; }

    /// <summary>
    /// Records a standalone RTT measurement in seconds and updates <see cref="SmoothedRttSeconds"/> and <see cref="JitterSeconds"/>.
    /// </summary>
    /// <param name="rttSeconds">The measured round-trip time in seconds.</param>
    public void RecordRttSample(double rttSeconds)
    {
        if (!double.IsFinite(rttSeconds))
        {
            return;
        }

        double clamped = rttSeconds < 0.0 ? 0.0 : rttSeconds;
        if (SampleCount == 0)
        {
            SmoothedRttSeconds = clamped;
            JitterSeconds = 0.0;
        }
        else
        {
            double diff = System.Math.Abs(clamped - SmoothedRttSeconds);
            JitterSeconds += (diff - JitterSeconds) * JitterAlpha;
            SmoothedRttSeconds += (clamped - SmoothedRttSeconds) * RttAlpha;
        }

        SampleCount++;
    }

    /// <summary>
    /// Records an NTP-style client/server sync sample, updating RTT, jitter, estimated server-tick offset, and <see cref="TimeDilationFactor"/>.
    /// </summary>
    /// <param name="clientSendTimeSeconds">The client local timestamp when the sync request was sent.</param>
    /// <param name="clientReceiveTimeSeconds">The client local timestamp when the server response arrived.</param>
    /// <param name="serverTick">The server <see cref="NetTick"/> stamped in the response.</param>
    /// <param name="clientTickAtReceive">The client <see cref="NetTick"/> when the response arrived.</param>
    /// <param name="tickRateHz">The fixed simulation tick rate in Hz.</param>
    /// <param name="serverInputBufferDepth">Optional server-reported input buffer depth in ticks; pass a negative value when unavailable.</param>
    public void RecordSyncSample(
        double clientSendTimeSeconds,
        double clientReceiveTimeSeconds,
        NetTick serverTick,
        NetTick clientTickAtReceive,
        int tickRateHz,
        int serverInputBufferDepth = -1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tickRateHz);

        double rtt = clientReceiveTimeSeconds - clientSendTimeSeconds;
        if (rtt < 0.0 || !double.IsFinite(rtt))
        {
            rtt = 0.0;
        }

        bool first = SampleCount == 0;
        RecordRttSample(rtt);

        double halfRttTicks = (rtt * 0.5) * tickRateHz;
        double sampleOffset = serverTick.Difference(clientTickAtReceive) + halfRttTicks;
        if (first)
        {
            EstimatedServerTickOffset = sampleOffset;
        }
        else
        {
            EstimatedServerTickOffset += (sampleOffset - EstimatedServerTickOffset) * OffsetAlpha;
        }

        if (serverInputBufferDepth >= 0)
        {
            UpdateDilationFromBufferDepth(serverInputBufferDepth, TargetLeadTicks);
        }
        else
        {
            // Desired client lead over server: halfRttTicks + TargetLeadTicks + jitter margin.
            double jitterTicks = JitterSeconds * tickRateHz;
            double desiredClientAhead = (SmoothedRttSeconds * 0.5 * tickRateHz) + TargetLeadTicks + jitterTicks;
            double currentClientAhead = -EstimatedServerTickOffset;
            double error = desiredClientAhead - currentClientAhead;
            ApplyProportionalDilation(error);
        }
    }

    /// <summary>
    /// Adjusts <see cref="TimeDilationFactor"/> gently based on the server's observed input buffer depth.
    /// Positive error (buffer too shallow) speeds the client up slightly; negative error (buffer too deep) slows it down.
    /// </summary>
    /// <param name="observedBufferDepth">The number of buffered future inputs observed on the server.</param>
    /// <param name="targetDepth">The desired buffered depth in ticks.</param>
    public void UpdateDilationFromBufferDepth(int observedBufferDepth, float targetDepth = 2.0f)
    {
        double error = targetDepth - observedBufferDepth;
        ApplyProportionalDilation(error);
    }

    /// <summary>
    /// Estimates the current authoritative server tick corresponding to <paramref name="localTick"/>.
    /// </summary>
    /// <param name="localTick">The client's current local tick.</param>
    /// <returns>The estimated server <see cref="NetTick"/>.</returns>
    public NetTick EstimateServerTick(NetTick localTick)
    {
        int rounded = (int)System.Math.Round(EstimatedServerTickOffset);
        return new NetTick(unchecked((uint)(localTick.Value + rounded)));
    }

    /// <summary>
    /// Resets all accumulated RTT, jitter, offset, and time-dilation state.
    /// </summary>
    public void Reset()
    {
        SmoothedRttSeconds = 0.0;
        JitterSeconds = 0.0;
        EstimatedServerTickOffset = 0.0;
        TimeDilationFactor = 1.0f;
        SampleCount = 0;
    }

    private void ApplyProportionalDilation(double tickError)
    {
        if (System.Math.Abs(tickError) < 0.25)
        {
            TimeDilationFactor = 1.0f;
            return;
        }

        float delta = (float)System.Math.Clamp(tickError * 0.015, -MaxDilation, MaxDilation);
        TimeDilationFactor = 1.0f + delta;
    }
}

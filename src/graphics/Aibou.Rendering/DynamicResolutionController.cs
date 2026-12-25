namespace Aibou.Rendering;

/// <summary>Adjusts internal render resolution from frame-time samples using hysteresis and gradual recovery.</summary>
internal sealed class DynamicResolutionController
{
    internal readonly record struct State(uint Width, uint Height, double Scale, bool Changed);

    private readonly double _targetFrameTimeMilliseconds;
    private readonly double _minimumScale;
    private readonly double _maximumScale;
    private readonly double _scaleStep;
    private readonly double _downscaleThreshold;
    private readonly double _recoveryThreshold;
    private readonly int _framesToDownscale;
    private readonly int _framesToRecover;
    private uint _outputWidth;
    private uint _outputHeight;
    private int _overBudgetFrames;
    private int _recoveryFrames;
    private bool _initialized;

    /// <summary>
    /// Creates a controller. Over-budget frames must exceed the target by the downscale ratio;
    /// recovery requires sustained frame times below the recovery ratio.
    /// </summary>
    internal DynamicResolutionController(
        double targetFrameTimeMilliseconds = 16.67,
        double minimumScale = 0.5,
        double maximumScale = 1.0,
        double scaleStep = 0.05,
        int framesToDownscale = 6,
        int framesToRecover = 30,
        double downscaleThreshold = 1.05,
        double recoveryThreshold = 0.85)
    {
        if (!double.IsFinite(targetFrameTimeMilliseconds) || targetFrameTimeMilliseconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetFrameTimeMilliseconds));
        }
        if (!double.IsFinite(minimumScale) || minimumScale <= 0 || minimumScale > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumScale));
        }
        if (!double.IsFinite(maximumScale) || maximumScale < minimumScale || maximumScale > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumScale));
        }
        if (!double.IsFinite(scaleStep) || scaleStep <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleStep));
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesToDownscale);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesToRecover);
        if (!double.IsFinite(downscaleThreshold) || downscaleThreshold <= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(downscaleThreshold));
        }
        if (!double.IsFinite(recoveryThreshold) || recoveryThreshold <= 0 || recoveryThreshold >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(recoveryThreshold));
        }

        _targetFrameTimeMilliseconds = targetFrameTimeMilliseconds;
        _minimumScale = minimumScale;
        _maximumScale = maximumScale;
        _scaleStep = scaleStep;
        _framesToDownscale = framesToDownscale;
        _framesToRecover = framesToRecover;
        _downscaleThreshold = downscaleThreshold;
        _recoveryThreshold = recoveryThreshold;
    }

    /// <summary>Gets the most recently selected state. Call <see cref="Reset"/> before the first update.</summary>
    internal State Current { get; private set; }

    /// <summary>
    /// Resets to maximum scale for the supplied output size and clears all hysteresis history.
    /// </summary>
    internal State Reset(uint outputWidth, uint outputHeight)
    {
        ValidateDimensions(outputWidth, outputHeight);
        bool changed = !_initialized || Current.Width != outputWidth || Current.Height != outputHeight ||
            Current.Scale != _maximumScale;
        _outputWidth = outputWidth;
        _outputHeight = outputHeight;
        _overBudgetFrames = 0;
        _recoveryFrames = 0;
        _initialized = true;
        Current = CreateState(_maximumScale, changed);
        return Current;
    }

    /// <summary>
    /// Feeds a frame-time sample in milliseconds and returns the current internal dimensions.
    /// Invalid or non-positive samples are ignored. An output-size change preserves the current scale
    /// and clears the sample history.
    /// </summary>
    internal State Update(double frameTimeMilliseconds, uint outputWidth, uint outputHeight)
    {
        if (!_initialized)
        {
            throw new InvalidOperationException("Reset the dynamic resolution controller before updating it.");
        }
        ValidateDimensions(outputWidth, outputHeight);

        bool outputChanged = outputWidth != _outputWidth || outputHeight != _outputHeight;
        if (outputChanged || !double.IsFinite(frameTimeMilliseconds) || frameTimeMilliseconds <= 0)
        {
            _outputWidth = outputWidth;
            _outputHeight = outputHeight;
            _overBudgetFrames = 0;
            _recoveryFrames = 0;
        }

        uint previousWidth = Current.Width;
        uint previousHeight = Current.Height;
        if (!outputChanged && double.IsFinite(frameTimeMilliseconds) && frameTimeMilliseconds > 0)
        {
            if (frameTimeMilliseconds > _targetFrameTimeMilliseconds * _downscaleThreshold)
            {
                _recoveryFrames = 0;
                if (++_overBudgetFrames >= _framesToDownscale)
                {
                    _overBudgetFrames = 0;
                    Current = CreateState(System.Math.Max(_minimumScale, Current.Scale - _scaleStep), false);
                }
            }
            else if (frameTimeMilliseconds < _targetFrameTimeMilliseconds * _recoveryThreshold)
            {
                _overBudgetFrames = 0;
                if (++_recoveryFrames >= _framesToRecover)
                {
                    _recoveryFrames = 0;
                    Current = CreateState(System.Math.Min(_maximumScale, Current.Scale + _scaleStep), false);
                }
            }
            else
            {
                _overBudgetFrames = 0;
                _recoveryFrames = 0;
            }
        }

        State next = CreateState(Current.Scale, false);
        Current = next with { Changed = previousWidth != next.Width || previousHeight != next.Height };
        return Current;
    }

    private State CreateState(double scale, bool changed)
    {
        uint width = ScaleDimension(_outputWidth, scale);
        uint height = ScaleDimension(_outputHeight, scale);
        return new State(width, height, scale, changed);
    }

    private static uint ScaleDimension(uint outputDimension, double scale)
    {
        double scaled = System.Math.Round(outputDimension * scale, MidpointRounding.AwayFromZero);
        return (uint)System.Math.Clamp(scaled, 1, outputDimension);
    }

    private static void ValidateDimensions(uint width, uint height)
    {
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
    }
}

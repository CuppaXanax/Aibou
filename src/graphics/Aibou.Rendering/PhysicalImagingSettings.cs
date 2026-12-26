using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Opt-in physical exposure, white-balance, display, and luminance-diagnostic settings.</summary>
public sealed class PhysicalImagingSettings
{
    private readonly Dictionary<int, ViewMeterState> _viewStates = [];
    private int _activeViewIndex;
    private string? _displayViewLutCube;
    private OcioCubeLut? _displayViewLut;
    private bool _displayViewLutParsed;

    /// <summary>Chooses legacy scene exposure, physical manual exposure, or deterministic metering.</summary>
    public PhysicalExposureSource ExposureSource { get; set; } = PhysicalExposureSource.Manual;
    /// <summary>Lens f-number used by manual EV100 exposure.</summary>
    public double FNumber { get; set; } = 5.6d;
    /// <summary>Exposure duration in seconds used by manual EV100 exposure.</summary>
    public double ExposureTimeSeconds { get; set; } = 1d / 60d;
    /// <summary>ISO sensitivity used by manual EV100 exposure.</summary>
    public double Iso { get; set; } = 100d;
    /// <summary>Exposure compensation in stops; positive values brighten the image.</summary>
    public double ExposureCompensationEv { get; set; }
    /// <summary>Linear red, green, and blue white-balance gains.</summary>
    public Vector3 WhiteBalanceGains { get; set; } = Vector3.One;
    /// <summary>Colorimetry and transfer function of tagged input images.</summary>
    public PhysicalColorEncoding InputColorEncoding { get; set; } = PhysicalColorEncoding.SceneLinearRec709;
    /// <summary>Serializable grading controls applied after exposure and white balance.</summary>
    public PhysicalColorGrade ColorGrade { get; set; } = new();
    /// <summary>Amount of neighborhood-adaptive exposure, from zero (disabled) to one.</summary>
    public float LocalExposureStrength { get; set; }
    /// <summary>Half-width of the local exposure box filter in pixels.</summary>
    public int LocalExposureRadiusPixels { get; set; } = 16;
    /// <summary>Display tone transform applied after white balance and exposure.</summary>
    public PhysicalDisplayTransform DisplayTransform { get; set; } = PhysicalDisplayTransform.Aces;
    /// <summary>
    /// Optional baked OCIO display/view .cube asset. It receives exposed, white-balanced, graded scene-linear
    /// Rec.709 values and must output an sRGB-encoded display/view signal. It replaces
    /// <see cref="DisplayTransform"/> for SDR; the baked signal is decoded to display-linear internally and
    /// the final output transfer is applied exactly once. HDR output ignores this SDR LUT. The cube text is
    /// embedded so profiles remain self-contained.
    /// </summary>
    public string? DisplayViewLutCube
    {
        get => _displayViewLutCube;
        set
        {
            if (string.Equals(_displayViewLutCube, value, StringComparison.Ordinal))
            {
                return;
            }
            _displayViewLutCube = value;
            _displayViewLut = null;
            _displayViewLutParsed = false;
        }
    }
    /// <summary>Preferred display signal. Backends may select a supported fallback.</summary>
    public PhysicalDisplayOutputMode OutputMode { get; set; } = PhysicalDisplayOutputMode.SdrSrgb;
    /// <summary>Display characterization used by SDR, HDR10, and scRGB output transforms.</summary>
    public PhysicalDisplayCalibration DisplayCalibration { get; set; } = new();
    /// <summary>Optional luminance diagnostic rendered instead of scene color.</summary>
    public PhysicalDiagnosticMode DiagnosticMode { get; set; }
    /// <summary>Lower base-two log luminance bound for false-color diagnostics.</summary>
    public double FalseColorMinimumEv { get; set; } = -8d;
    /// <summary>Upper base-two log luminance bound for false-color diagnostics.</summary>
    public double FalseColorMaximumEv { get; set; } = 8d;
    /// <summary>Fraction of darkest histogram samples excluded from metering.</summary>
    public double MeteringLowerClipFraction { get; set; } = 0.01d;
    /// <summary>Fraction of brightest histogram samples excluded from metering.</summary>
    public double MeteringUpperClipFraction { get; set; } = 0.01d;
    /// <summary>Deterministic pixel stride used to limit metering work.</summary>
    public int MeteringSampleStride { get; set; } = 1;
    /// <summary>Maximum number of metering pixels examined in a frame.</summary>
    public int MaximumMeteringSamples { get; set; } = 65536;
    /// <summary>Adaptation rate when exposure gain increases, in inverse seconds.</summary>
    public double MeteringSpeedUp { get; set; } = 3d;
    /// <summary>Adaptation rate when exposure gain decreases, in inverse seconds.</summary>
    public double MeteringSpeedDown { get; set; } = 1d;
    /// <summary>Lower bound for physical exposure gain.</summary>
    public double MinimumExposureGain { get; set; } = 1e-4d;
    /// <summary>Upper bound for physical exposure gain.</summary>
    public double MaximumExposureGain { get; set; } = 1e4d;
    /// <summary>Exposure gain used before a metered frame is available.</summary>
    public double InitialMeteredGain { get; set; } = 1d;
    /// <summary>Optional fixed metering gain, which disables the readback requirement.</summary>
    public double? FixedMeteringGain { get; set; }

    /// <summary>Gets whether an unexposed frame readback is needed for metering.</summary>
    public bool RequiresMetering =>
        ExposureSource == PhysicalExposureSource.Metered && FixedMeteringGain is null;

    /// <summary>Loads and validates a baked display/view .cube asset from a file.</summary>
    /// <param name="path">Path to the self-contained .cube text file.</param>
    public void LoadDisplayViewLutFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        SetDisplayViewLutCube(File.ReadAllText(path));
    }

    /// <summary>Embeds and validates baked display/view .cube text in this profile.</summary>
    /// <param name="cubeText">The .cube transform from scene-linear Rec.709 to an sRGB-encoded display/view signal.</param>
    public void SetDisplayViewLutCube(string cubeText)
    {
        ArgumentNullException.ThrowIfNull(cubeText);
        using var reader = new StringReader(cubeText);
        OcioCubeLut parsed = OcioCubeLut.Parse(reader);
        DisplayViewLutCube = cubeText;
        _displayViewLut = parsed;
        _displayViewLutParsed = true;
    }

    internal OcioCubeLut? GetDisplayViewLut()
    {
        if (string.IsNullOrWhiteSpace(_displayViewLutCube))
        {
            return null;
        }
        if (!_displayViewLutParsed)
        {
            using var reader = new StringReader(_displayViewLutCube);
            _displayViewLut = OcioCubeLut.Parse(reader);
            _displayViewLutParsed = true;
        }
        return _displayViewLut;
    }

    internal int ActiveViewIndex
    {
        get => _activeViewIndex;
        set
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "View index must not be negative.");
            }

            _activeViewIndex = value;
        }
    }

    internal double GetExposureGain(int viewIndex)
        => GetExposureGain(viewIndex, null);

    internal double GetExposureGain(int viewIndex, uint resetVersion)
        => GetExposureGain(viewIndex, (uint?)resetVersion);

    private double GetExposureGain(int viewIndex, uint? resetVersion)
    {
        if (viewIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex), viewIndex, "View index must not be negative.");
        }

        ValidateForRendering();
        if (resetVersion is { } currentResetVersion)
        {
            ResetMeteringStateForCut(viewIndex, currentResetVersion);
        }

        double gain = ExposureSource switch
        {
            PhysicalExposureSource.Legacy => 1d,
            PhysicalExposureSource.Manual =>
                PhysicalExposure.ComputeManualGain(FNumber, ExposureTimeSeconds, Iso, ExposureCompensationEv),
            PhysicalExposureSource.Metered =>
                FixedMeteringGain is { } fixedGain
                    ? ClampGain(fixedGain)
                    : _viewStates.TryGetValue(viewIndex, out ViewMeterState? state)
                        ? state.Gain
                    : ClampGain(InitialMeteredGain),
            _ => throw new NotSupportedException($"Unsupported physical exposure source '{ExposureSource}'.")
        };
        float gpuGain = (float)gain;
        if (!float.IsFinite(gpuGain) || gpuGain <= 0f)
        {
            throw new InvalidOperationException(
                "The selected exposure settings must produce a finite positive GPU float gain.");
        }

        return gain;
    }

    private void ResetMeteringStateForCut(int viewIndex, uint resetVersion)
    {
        if (ExposureSource != PhysicalExposureSource.Metered ||
            FixedMeteringGain is not null ||
            !_viewStates.TryGetValue(viewIndex, out ViewMeterState? state) ||
            !state.HasFrame ||
            state.ResetVersion == resetVersion)
        {
            return;
        }

        state.Gain = ClampGain(InitialMeteredGain);
        state.TimeSeconds = 0d;
        state.FrameIndex = 0;
        state.ResetVersion = resetVersion;
        state.SampledPixels = 0;
        state.IgnoredPixels = 0;
        state.LowClampedPixels = 0;
        state.HighClampedPixels = 0;
        state.Histogram.AsSpan().Clear();
        state.HasFrame = false;
    }

    internal void MeterFrame(
        ReadOnlySpan<Half> rgba,
        int viewIndex,
        ulong frameIndex,
        double timeSeconds,
        uint resetVersion)
    {
        if (!RequiresMetering)
        {
            return;
        }

        if (viewIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex), viewIndex, "View index must not be negative.");
        }

        if (!double.IsFinite(timeSeconds) || timeSeconds < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(timeSeconds), timeSeconds, "Time must be finite and nonnegative.");
        }

        if ((rgba.Length & 3) != 0)
        {
            throw new ArgumentException("Metering input must contain complete RGBA pixels.", nameof(rgba));
        }

        ValidateForRendering();
        ViewMeterState state = GetOrCreateState(viewIndex);
        if (state.HasFrame && state.ResetVersion == resetVersion && frameIndex <= state.FrameIndex)
        {
            return;
        }

        Span<int> histogram = state.Histogram;
        histogram.Clear();
        int sampled = 0;
        int ignored = 0;
        int lowClamped = 0;
        int highClamped = 0;
        int stride = MeteringSampleStride;
        int pixelCount = rgba.Length / 4;
        int sampleLimit = MaximumMeteringSamples;
        int considered = 0;
        double scale = PhysicalExposure.MeteringHistogramBinCount /
            (PhysicalExposure.MeteringLog2LuminanceMaximum - PhysicalExposure.MeteringLog2LuminanceMinimum);

        for (int pixel = 0; pixel < pixelCount && considered < sampleLimit; pixel += stride)
        {
            considered++;
            int offset = pixel * 4;
            float alpha = (float)rgba[offset + 3];
            float red = (float)rgba[offset];
            float green = (float)rgba[offset + 1];
            float blue = (float)rgba[offset + 2];
            if (!float.IsFinite(alpha) || alpha <= 0f ||
                !float.IsFinite(red) || !float.IsFinite(green) || !float.IsFinite(blue))
            {
                ignored++;
                continue;
            }

            double luminance = System.Math.Max(0d,
                System.Math.Max(0d, red) * 0.2126d +
                System.Math.Max(0d, green) * 0.7152d +
                System.Math.Max(0d, blue) * 0.0722d);
            if (luminance <= 0d || !double.IsFinite(luminance))
            {
                ignored++;
                continue;
            }

            double logLuminance = System.Math.Log2(luminance);
            if (logLuminance < PhysicalExposure.MeteringLog2LuminanceMinimum)
            {
                lowClamped++;
            }
            else if (logLuminance > PhysicalExposure.MeteringLog2LuminanceMaximum)
            {
                highClamped++;
            }

            int bin = (int)((logLuminance - PhysicalExposure.MeteringLog2LuminanceMinimum) * scale);
            bin = System.Math.Clamp(bin, 0, histogram.Length - 1);
            histogram[bin]++;
            sampled++;
        }

        if (sampled > 0)
        {
            double targetGain = FixedMeteringGain is { } fixedGain
                ? ClampGain(fixedGain)
                : ClampGain(PhysicalExposure.ComputeMeteredGain(
                    GetClippedMedianLuminance(histogram, sampled), ExposureCompensationEv));
            double elapsed = state.HasFrame && state.ResetVersion == resetVersion
                ? System.Math.Max(0d, timeSeconds - state.TimeSeconds)
                : 0d;
            if (state.HasFrame && state.ResetVersion == resetVersion && elapsed > 0d && FixedMeteringGain is null)
            {
                double speed = targetGain > state.Gain ? MeteringSpeedUp : MeteringSpeedDown;
                double amount = 1d - System.Math.Exp(-elapsed * speed);
                state.Gain += (targetGain - state.Gain) * amount;
            }
            else
            {
                state.Gain = targetGain;
            }
        }
        else if (!state.HasFrame || state.ResetVersion != resetVersion)
        {
            state.Gain = ClampGain(InitialMeteredGain);
        }

        state.FrameIndex = frameIndex;
        state.TimeSeconds = timeSeconds;
        state.ResetVersion = resetVersion;
        state.HasFrame = true;
        state.SampledPixels = sampled;
        state.IgnoredPixels = ignored;
        state.LowClampedPixels = lowClamped;
        state.HighClampedPixels = highClamped;
    }

    /// <summary>Returns a diagnostic snapshot for a view, including its histogram and exposure state.</summary>
    public PhysicalImagingDiagnostics GetDiagnostics(int viewIndex)
    {
        if (viewIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewIndex), viewIndex, "View index must not be negative.");
        }

        if (!_viewStates.TryGetValue(viewIndex, out ViewMeterState? state))
        {
            return new PhysicalImagingDiagnostics(
                ExposureSource,
                PhysicalLuminanceUnit.CandelaPerSquareMetre,
                GetExposureGain(viewIndex),
                0,
                0,
                0,
                0,
                MeteringLowerClipFraction,
                MeteringUpperClipFraction,
                new int[PhysicalExposure.MeteringHistogramBinCount]);
        }

        return new PhysicalImagingDiagnostics(
            ExposureSource,
            PhysicalLuminanceUnit.CandelaPerSquareMetre,
            state.Gain,
            state.SampledPixels,
            state.IgnoredPixels,
            state.LowClampedPixels,
            state.HighClampedPixels,
            MeteringLowerClipFraction,
            MeteringUpperClipFraction,
            state.Histogram);
    }

    /// <summary>Describes tagged input colorimetry, exposure, and output signal for a view.</summary>
    public PhysicalImageMetadata GetImageMetadata(int viewIndex)
    {
        return new PhysicalImageMetadata(
            InputColorEncoding.Primaries.ToString(),
            InputColorEncoding.Primaries == PhysicalColorPrimaries.AcesCg ? "D60" : "D65",
            InputColorEncoding.TransferFunction.ToString(),
            OutputMode switch
            {
                PhysicalDisplayOutputMode.SdrSrgb => "sRGB",
                PhysicalDisplayOutputMode.Hdr10Pq => "PQ",
                PhysicalDisplayOutputMode.ScRgb => "Linear",
                _ => "Unknown"
            },
            "Straight",
            ExposureSource,
            GetExposureGain(viewIndex),
            DisplayTransform)
        {
            OutputPrimaries = OutputMode == PhysicalDisplayOutputMode.Hdr10Pq ? "Rec.2020" : "Rec.709",
            OutputWhitePoint = "D65"
        };
    }

    /// <summary>Transforms tagged straight-alpha RGBA into display-linear data for movie PNG encoding.</summary>
    /// <param name="linearStraightAlphaRgba">Unexposed RGB pixels using <see cref="InputColorEncoding"/> and linear alpha, overwritten in place.</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    public void MoviePngDisplayTransform(Span<float> linearStraightAlphaRgba, int width, int height)
    {
        PhysicalColorPipeline.TransformToDisplayLinear(linearStraightAlphaRgba, width, height, this, ActiveViewIndex);
    }

    /// <summary>Transforms tagged half-float RGBA pixels to sRGB-encoded RGBA8 display pixels.</summary>
    /// <param name="unexposedRgba">Unexposed straight-alpha RGBA pixels using <see cref="InputColorEncoding"/>.</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="viewIndex">View whose exposure history is used.</param>
    /// <returns>RGBA8 pixels with sRGB color channels and linear alpha.</returns>
    public byte[] TransformForPng(ReadOnlySpan<Half> unexposedRgba, int width, int height, int viewIndex = 0)
    {
        int byteCount = GetImageByteCount(unexposedRgba.Length, width, height);
        byte[] result = new byte[byteCount];
        TransformForPng(unexposedRgba, width, height, result, viewIndex);
        return result;
    }

    /// <summary>Transforms tagged half-float RGBA pixels into sRGB-encoded RGBA8 display pixels.</summary>
    /// <param name="unexposedRgba">Unexposed straight-alpha RGBA pixels using <see cref="InputColorEncoding"/>.</param>
    /// <param name="width">Image width in pixels.</param>
    /// <param name="height">Image height in pixels.</param>
    /// <param name="destination">Destination for sRGB RGBA8 pixels.</param>
    /// <param name="viewIndex">View whose exposure history is used.</param>
    public void TransformForPng(
        ReadOnlySpan<Half> unexposedRgba,
        int width,
        int height,
        Span<byte> destination,
        int viewIndex = 0)
    {
        int byteCount = GetImageByteCount(unexposedRgba.Length, width, height);
        if (destination.Length < byteCount)
        {
            throw new ArgumentException("Destination must have room for RGBA8 pixels.", nameof(destination));
        }

        var linearPixels = new float[byteCount];
        int pixels = width * height;
        for (int pixel = 0; pixel < pixels; pixel++)
        {
            int source = pixel * 4;
            float alpha = float.IsFinite((float)unexposedRgba[source + 3])
                ? System.Math.Clamp((float)unexposedRgba[source + 3], 0f, 1f)
                : 0f;
            linearPixels[source] = (float)unexposedRgba[source];
            linearPixels[source + 1] = (float)unexposedRgba[source + 1];
            linearPixels[source + 2] = (float)unexposedRgba[source + 2];
            linearPixels[source + 3] = alpha;
        }
        PhysicalColorPipeline.TransformToDisplayLinear(linearPixels, width, height, this, viewIndex);
        for (int pixel = 0; pixel < pixels; pixel++)
        {
            int offset = pixel * 4;
            destination[offset] = ToByte(LinearToSrgb(linearPixels[offset]));
            destination[offset + 1] = ToByte(LinearToSrgb(linearPixels[offset + 1]));
            destination[offset + 2] = ToByte(LinearToSrgb(linearPixels[offset + 2]));
            destination[offset + 3] = ToByte(linearPixels[offset + 3]);
        }
    }

    internal void ValidateForRendering()
    {
        if (ExposureSource != PhysicalExposureSource.Legacy &&
            ExposureSource != PhysicalExposureSource.Manual &&
            ExposureSource != PhysicalExposureSource.Metered)
        {
            throw new NotSupportedException($"Unsupported physical exposure source '{ExposureSource}'.");
        }

        if (DisplayTransform != PhysicalDisplayTransform.Aces &&
            DisplayTransform != PhysicalDisplayTransform.AgX &&
            DisplayTransform != PhysicalDisplayTransform.Reinhard &&
            DisplayTransform != PhysicalDisplayTransform.Linear)
        {
            throw new NotSupportedException($"Unsupported physical display transform '{DisplayTransform}'.");
        }

        if (DiagnosticMode != PhysicalDiagnosticMode.None &&
            DiagnosticMode != PhysicalDiagnosticMode.FalseColorLuminance)
        {
            throw new NotSupportedException($"Unsupported physical diagnostic mode '{DiagnosticMode}'.");
        }

        ValidatePositiveFinite(FNumber, nameof(FNumber));
        ValidatePositiveFinite(ExposureTimeSeconds, nameof(ExposureTimeSeconds));
        ValidatePositiveFinite(Iso, nameof(Iso));
        ValidateFinite(ExposureCompensationEv, nameof(ExposureCompensationEv));
        ValidatePositiveFinite(WhiteBalanceGains.X, nameof(WhiteBalanceGains));
        ValidatePositiveFinite(WhiteBalanceGains.Y, nameof(WhiteBalanceGains));
        ValidatePositiveFinite(WhiteBalanceGains.Z, nameof(WhiteBalanceGains));
        ArgumentNullException.ThrowIfNull(InputColorEncoding);
        InputColorEncoding.Validate();
        ArgumentNullException.ThrowIfNull(ColorGrade);
        ColorGrade.Validate();
        _ = GetDisplayViewLut();
        if (!float.IsFinite(LocalExposureStrength) || LocalExposureStrength < 0f || LocalExposureStrength > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(LocalExposureStrength), "Local exposure strength must be in [0, 1].");
        }
        if (LocalExposureRadiusPixels < 0 || LocalExposureRadiusPixels > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(LocalExposureRadiusPixels), "Local exposure radius must be in [0, 4096].");
        }
        if ((byte)OutputMode > (byte)PhysicalDisplayOutputMode.ScRgb)
        {
            throw new NotSupportedException($"Unsupported physical output mode '{OutputMode}'.");
        }
        ArgumentNullException.ThrowIfNull(DisplayCalibration);
        DisplayCalibration.Validate();
        ValidateFinite(FalseColorMinimumEv, nameof(FalseColorMinimumEv));
        ValidateFinite(FalseColorMaximumEv, nameof(FalseColorMaximumEv));
        if (FalseColorMaximumEv <= FalseColorMinimumEv)
        {
            throw new ArgumentOutOfRangeException(nameof(FalseColorMaximumEv), "False-color maximum must exceed minimum.");
        }

        ValidateFinite(MeteringLowerClipFraction, nameof(MeteringLowerClipFraction));
        ValidateFinite(MeteringUpperClipFraction, nameof(MeteringUpperClipFraction));
        if (MeteringLowerClipFraction < 0d || MeteringUpperClipFraction < 0d ||
            MeteringLowerClipFraction + MeteringUpperClipFraction >= 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(MeteringLowerClipFraction),
                "Metering clipping fractions must be nonnegative and sum to less than one.");
        }

        if (MeteringSampleStride <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MeteringSampleStride), "Metering sample stride must be positive.");
        }

        if (MaximumMeteringSamples <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumMeteringSamples), "The meter sample limit must be positive.");
        }

        ValidateFinite(MeteringSpeedUp, nameof(MeteringSpeedUp));
        ValidateFinite(MeteringSpeedDown, nameof(MeteringSpeedDown));
        if (MeteringSpeedUp < 0d || MeteringSpeedDown < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(MeteringSpeedUp), "Metering adaptation speeds must be nonnegative.");
        }

        ValidatePositiveFinite(MinimumExposureGain, nameof(MinimumExposureGain));
        ValidatePositiveFinite(MaximumExposureGain, nameof(MaximumExposureGain));
        if (MaximumExposureGain < MinimumExposureGain)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumExposureGain), "Maximum exposure gain must not be below minimum.");
        }

        ValidatePositiveFinite(InitialMeteredGain, nameof(InitialMeteredGain));
        if (FixedMeteringGain is { } fixedGain)
        {
            ValidatePositiveFinite(fixedGain, nameof(FixedMeteringGain));
        }

        if (ExposureSource == PhysicalExposureSource.Manual)
        {
            _ = PhysicalExposure.ComputeManualGain(FNumber, ExposureTimeSeconds, Iso, ExposureCompensationEv);
        }
    }

    private ViewMeterState GetOrCreateState(int viewIndex)
    {
        if (!_viewStates.TryGetValue(viewIndex, out ViewMeterState? state))
        {
            state = new ViewMeterState();
            _viewStates.Add(viewIndex, state);
        }

        return state;
    }

    private double GetClippedMedianLuminance(ReadOnlySpan<int> histogram, int count)
    {
        int lower = (int)System.Math.Floor(count * MeteringLowerClipFraction);
        int upperExclusive = count - (int)System.Math.Floor(count * MeteringUpperClipFraction);
        int rank = lower + (upperExclusive - lower - 1) / 2;
        int cumulative = 0;
        int bin = 0;
        for (; bin < histogram.Length; bin++)
        {
            cumulative += histogram[bin];
            if (cumulative > rank)
            {
                break;
            }
        }

        double logRange = PhysicalExposure.MeteringLog2LuminanceMaximum -
            PhysicalExposure.MeteringLog2LuminanceMinimum;
        double logLuminance = PhysicalExposure.MeteringLog2LuminanceMinimum +
            (System.Math.Min(bin, histogram.Length - 1) + 0.5d) * logRange / histogram.Length;
        return System.Math.Pow(2d, logLuminance);
    }

    private double ClampGain(double gain)
    {
        ValidatePositiveFinite(gain, nameof(gain));
        return System.Math.Clamp(gain, MinimumExposureGain, MaximumExposureGain);
    }

    private static Vector3 TransformDisplayColor(Vector3 color, PhysicalDisplayTransform transform)
    {
        color = Vector3.Max(color, Vector3.Zero);
        return transform switch
        {
            PhysicalDisplayTransform.Aces => new Vector3(Aces(color.X), Aces(color.Y), Aces(color.Z)),
            PhysicalDisplayTransform.AgX => AgX(color),
            PhysicalDisplayTransform.Reinhard => color / (Vector3.One + color),
            PhysicalDisplayTransform.Linear => Vector3.Clamp(color, Vector3.Zero, Vector3.One),
            _ => throw new NotSupportedException($"Unsupported physical display transform '{transform}'.")
        };
    }

    private static float Aces(float value) =>
        System.Math.Clamp((value * (2.51f * value + 0.03f)) / (value * (2.43f * value + 0.59f) + 0.14f), 0f, 1f);

    private static Vector3 AgX(Vector3 color)
    {
        const float minEv = -12.47393f;
        const float maxEv = 4.026069f;
        Vector3 c = Multiply(color, new Vector3(0.84247906f, 0.0784336f, 0.079223745f),
            new Vector3(0.04232824f, 0.87846863f, 0.07916613f),
            new Vector3(0.042375654f, 0.0784336f, 0.87914294f));
        c = new Vector3(
            System.Math.Clamp(MathF.Log2(System.Math.Max(c.X, 1e-10f)), minEv, maxEv),
            System.Math.Clamp(MathF.Log2(System.Math.Max(c.Y, 1e-10f)), minEv, maxEv),
            System.Math.Clamp(MathF.Log2(System.Math.Max(c.Z, 1e-10f)), minEv, maxEv));
        c = (c - new Vector3(minEv)) / (maxEv - minEv);
        c = new Vector3(AgXContrast(c.X), AgXContrast(c.Y), AgXContrast(c.Z));
        c = Multiply(c, new Vector3(1.196879f, -0.09802088f, -0.09902974f),
            new Vector3(-0.05289685f, 1.1519032f, -0.09896118f),
            new Vector3(-0.052971635f, -0.09804345f, 1.1510737f));
        c = new Vector3(
            MathF.Pow(System.Math.Max(c.X, 0f), 2.2f),
            MathF.Pow(System.Math.Max(c.Y, 0f), 2.2f),
            MathF.Pow(System.Math.Max(c.Z, 0f), 2.2f));
        return Vector3.Clamp(c, Vector3.Zero, Vector3.One);
    }

    private static float AgXContrast(float x)
    {
        float x2 = x * x;
        float x4 = x2 * x2;
        return 15.5f * x4 * x2 - 40.14f * x4 * x + 31.96f * x4 -
            6.868f * x2 * x + 0.4298f * x2 + 0.1191f * x - 0.00232f;
    }

    private static Vector3 Multiply(Vector3 value, Vector3 column0, Vector3 column1, Vector3 column2) =>
        new(
            value.X * column0.X + value.Y * column0.Y + value.Z * column0.Z,
            value.X * column1.X + value.Y * column1.Y + value.Z * column1.Z,
            value.X * column2.X + value.Y * column2.Y + value.Z * column2.Z);

    private static float LinearToSrgb(float value)
    {
        value = System.Math.Clamp(value, 0f, 1f);
        return value <= 0.0031308f
            ? value * 12.92f
            : 1.055f * MathF.Pow(value, 1f / 2.4f) - 0.055f;
    }

    private static byte ToByte(float value) =>
        (byte)System.Math.Clamp(
            (int)MathF.Round(System.Math.Clamp(value, 0f, 1f) * byte.MaxValue),
            0,
            byte.MaxValue);

    private static int GetImageByteCount(int inputLength, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Image dimensions must be positive.");
        }

        int pixels;
        int componentCount;
        try
        {
            pixels = checked(width * height);
            componentCount = checked(pixels * 4);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Image dimensions exceed supported limits.");
        }

        if (inputLength != componentCount)
        {
            throw new ArgumentException("Input length must exactly match width × height RGBA pixels.", nameof(inputLength));
        }

        return componentCount;
    }

    private static void ValidatePositiveFinite(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            throw new ArgumentOutOfRangeException(name, value, "Value must be finite and greater than zero.");
        }
    }

    private static void ValidateFinite(double value, string name)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(name, value, "Value must be finite.");
        }
    }

    private sealed class ViewMeterState
    {
        public readonly int[] Histogram = new int[PhysicalExposure.MeteringHistogramBinCount];
        public double Gain = 1d;
        public double TimeSeconds;
        public ulong FrameIndex;
        public uint ResetVersion;
        public int SampledPixels;
        public int IgnoredPixels;
        public int LowClampedPixels;
        public int HighClampedPixels;
        public bool HasFrame;
    }
}

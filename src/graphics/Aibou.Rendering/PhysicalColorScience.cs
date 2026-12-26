using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Colorimetric decode, gamut conversion, and transfer encoding helpers.</summary>
public static class PhysicalColorScience
{
    private const float PqM1 = 2610f / 16384f;
    private const float PqM2 = 2523f / 32f;
    private const float PqC1 = 3424f / 4096f;
    private const float PqC2 = 2413f / 128f;
    private const float PqC3 = 2392f / 128f;

    /// <summary>Decodes tagged RGB values and converts them to linear Rec.709 working-space RGB.</summary>
    public static Vector3 DecodeToWorkingLinear(Vector3 encoded, PhysicalColorEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        encoding.Validate();
        Vector3 linear = new(
            DecodeTransfer(encoded.X, encoding.TransferFunction, encoding.ReferenceWhiteNits),
            DecodeTransfer(encoded.Y, encoding.TransferFunction, encoding.ReferenceWhiteNits),
            DecodeTransfer(encoded.Z, encoding.TransferFunction, encoding.ReferenceWhiteNits));
        return ConvertPrimaries(linear, encoding.Primaries, PhysicalColorPrimaries.Rec709);
    }

    /// <summary>Converts linear RGB between supported primary sets without applying a transfer function.</summary>
    public static Vector3 ConvertPrimaries(
        Vector3 linearRgb,
        PhysicalColorPrimaries source,
        PhysicalColorPrimaries destination)
    {
        if ((byte)source > (byte)PhysicalColorPrimaries.AcesCg)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        if ((byte)destination > (byte)PhysicalColorPrimaries.AcesCg)
        {
            throw new ArgumentOutOfRangeException(nameof(destination));
        }
        if (source == destination)
        {
            return linearRgb;
        }

        Vector3 rec709 = source switch
        {
            PhysicalColorPrimaries.Rec709 => linearRgb,
            PhysicalColorPrimaries.DisplayP3 => Multiply(
                linearRgb,
                1.2249401f, -0.2249404f, 0f,
                -0.0420569f, 1.0420571f, 0f,
                -0.0196376f, -0.0786361f, 1.0982735f),
            PhysicalColorPrimaries.Rec2020 => Multiply(
                linearRgb,
                1.660491f, -0.5876411f, -0.0728499f,
                -0.1245505f, 1.1328999f, -0.0083494f,
                -0.0181508f, -0.1005789f, 1.1187297f),
            PhysicalColorPrimaries.AcesCg => Multiply(
                linearRgb,
                1.7050515f, -0.6217907f, -0.0832584f,
                -0.1302571f, 1.1408028f, -0.0105485f,
                -0.0240033f, -0.1289688f, 1.1529721f),
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        return destination switch
        {
            PhysicalColorPrimaries.Rec709 => rec709,
            PhysicalColorPrimaries.DisplayP3 => Multiply(
                rec709,
                0.8225929f, 0.1775339f, 0f,
                0.0331995f, 0.9667835f, 0f,
                0.0170853f, 0.0723957f, 0.9103015f),
            PhysicalColorPrimaries.Rec2020 => Multiply(
                rec709,
                0.627404f, 0.329283f, 0.0433136f,
                0.069097f, 0.919540f, 0.0113612f,
                0.0163916f, 0.0880132f, 0.895595f),
            PhysicalColorPrimaries.AcesCg => Multiply(
                rec709,
                0.6130974f, 0.3395231f, 0.0473795f,
                0.0701937f, 0.9163539f, 0.0134524f,
                0.0206156f, 0.1095698f, 0.8698146f),
            _ => throw new ArgumentOutOfRangeException(nameof(destination))
        };
    }

    /// <summary>Encodes linear Rec.709 working-space RGB into the requested tagged output space.</summary>
    public static Vector3 EncodeFromWorkingLinear(Vector3 linearRec709, PhysicalColorEncoding encoding)
    {
        ArgumentNullException.ThrowIfNull(encoding);
        encoding.Validate();
        Vector3 linear = ConvertPrimaries(linearRec709, PhysicalColorPrimaries.Rec709, encoding.Primaries);
        return new Vector3(
            EncodeTransfer(linear.X, encoding.TransferFunction, encoding.ReferenceWhiteNits),
            EncodeTransfer(linear.Y, encoding.TransferFunction, encoding.ReferenceWhiteNits),
            EncodeTransfer(linear.Z, encoding.TransferFunction, encoding.ReferenceWhiteNits));
    }

    /// <summary>Decodes one transfer-function component into linear units relative to the reference white.</summary>
    public static float DecodeTransfer(float value, PhysicalTransferFunction transfer, float referenceWhiteNits = 100f)
    {
        ValidateTransferArguments(transfer, referenceWhiteNits);
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        return transfer switch
        {
            PhysicalTransferFunction.Linear => value,
            PhysicalTransferFunction.Srgb => value <= 0.04045f
                ? value / 12.92f
                : MathF.Pow((value + 0.055f) / 1.055f, 2.4f),
            PhysicalTransferFunction.Pq => DecodePq(value) * 10000f / referenceWhiteNits,
            PhysicalTransferFunction.Hlg => DecodeHlg(value) * 1000f / referenceWhiteNits,
            _ => throw new ArgumentOutOfRangeException(nameof(transfer))
        };
    }

    /// <summary>Encodes one component from linear units relative to the reference white.</summary>
    public static float EncodeTransfer(float value, PhysicalTransferFunction transfer, float referenceWhiteNits = 100f)
    {
        ValidateTransferArguments(transfer, referenceWhiteNits);
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        return transfer switch
        {
            PhysicalTransferFunction.Linear => value,
            PhysicalTransferFunction.Srgb => value <= 0.0031308f
                ? value * 12.92f
                : 1.055f * MathF.Pow(MathF.Max(value, 0f), 1f / 2.4f) - 0.055f,
            PhysicalTransferFunction.Pq => EncodePq(value * referenceWhiteNits / 10000f),
            PhysicalTransferFunction.Hlg => EncodeHlg(value * referenceWhiteNits / 1000f),
            _ => throw new ArgumentOutOfRangeException(nameof(transfer))
        };
    }

    private static float DecodePq(float value)
    {
        float p = MathF.Pow(Math.Clamp(value, 0f, 1f), 1f / PqM2);
        float numerator = MathF.Max(p - PqC1, 0f);
        float denominator = MathF.Max(PqC2 - PqC3 * p, 1e-8f);
        return MathF.Pow(numerator / denominator, 1f / PqM1);
    }

    private static float EncodePq(float normalizedNits)
    {
        float p = MathF.Pow(Math.Clamp(normalizedNits, 0f, 1f), PqM1);
        return MathF.Pow((PqC1 + PqC2 * p) / (1f + PqC3 * p), PqM2);
    }

    private static float DecodeHlg(float value)
    {
        const float a = 0.17883277f;
        const float b = 0.28466892f;
        const float c = 0.55991073f;
        value = Math.Clamp(value, 0f, 1f);
        return value <= 0.5f ? value * value / 3f : (MathF.Exp((value - c) / a) + b) / 12f;
    }

    private static float EncodeHlg(float sceneLinear)
    {
        const float a = 0.17883277f;
        const float b = 0.28466892f;
        const float c = 0.55991073f;
        sceneLinear = Math.Clamp(sceneLinear, 0f, 1f);
        return sceneLinear <= 1f / 12f ? MathF.Sqrt(3f * sceneLinear) : a * MathF.Log(12f * sceneLinear - b) + c;
    }

    private static Vector3 Multiply(
        Vector3 v,
        float m00, float m01, float m02,
        float m10, float m11, float m12,
        float m20, float m21, float m22) =>
        new(v.X * m00 + v.Y * m01 + v.Z * m02,
            v.X * m10 + v.Y * m11 + v.Z * m12,
            v.X * m20 + v.Y * m21 + v.Z * m22);

    private static void ValidateTransferArguments(PhysicalTransferFunction transfer, float referenceWhiteNits)
    {
        if ((byte)transfer > (byte)PhysicalTransferFunction.Hlg)
        {
            throw new ArgumentOutOfRangeException(nameof(transfer));
        }
        if (!float.IsFinite(referenceWhiteNits) || referenceWhiteNits <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(referenceWhiteNits));
        }
    }
}

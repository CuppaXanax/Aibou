using System.Numerics;
using Aibou.Compositing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class CompositingTests
{
    [Fact]
    public void ComposesLinearPremultipliedLayersWithMaskKeyAndTransform()
    {
        LinearRgba[] basePixels = [LinearRgba.FromStraight(0, 0, 1, 1), LinearRgba.FromStraight(0, 0, 1, 1)];
        LinearRgba[] overlayPixels =
        [
            LinearRgba.FromStraight(1, 0, 0, 1),
            LinearRgba.FromStraight(0, 1, 0, 1)
        ];
        LinearRgba[] mask = [new(0, 0, 0, .5f), new(0, 0, 0, 1)];
        CompositingLayer[] layers =
        [
            new(2, 1, basePixels, Matrix3x2.Identity),
            new(2, 1, overlayPixels, Matrix3x2.Identity, mask: mask, maskWidth: 2, maskHeight: 1,
                colorKey: ColorKey.Create(0, 1, 0))
        ];
        LinearRgba[] output = new LinearRgba[2];

        LinearCompositor.Compose(layers, output, 2, 1);

        Assert.Equal(new LinearRgba(.5f, 0, .5f, 1), output[0]);
        Assert.Equal(new LinearRgba(0, 0, 1, 1), output[1]);
    }

    [Fact]
    public void PremultipliedOverUsesLinearChannelsAndFractionalTransform()
    {
        LinearRgba[] pixels = [LinearRgba.FromStraight(1, 0, 0, .5f)];
        CompositingLayer[] layers =
        [
            new(1, 1, pixels, Matrix3x2.CreateTranslation(1, 0))
        ];
        LinearRgba[] output = new LinearRgba[2];

        LinearCompositor.Compose(layers, output, 2, 1);

        Assert.Equal(default, output[0]);
        Assert.Equal(new LinearRgba(.5f, 0, 0, .5f), output[1]);
    }

    [Fact]
    public void ComposeIntoCallerBufferDoesNotAllocateAfterWarmup()
    {
        LinearRgba[] pixels = [LinearRgba.FromStraight(.2f, .4f, .6f, .75f)];
        CompositingLayer[] layers = [new(1, 1, pixels, Matrix3x2.Identity)];
        LinearRgba[] output = new LinearRgba[1];
        LinearCompositor.Compose(layers, output, 1, 1);
        LinearCompositor.Compose(layers, output, 1, 1);
        long before = GC.GetAllocatedBytesForCurrentThread();

        LinearCompositor.Compose(layers, output, 1, 1);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void InvalidTransformIsRejectedBeforeOutputIsModified()
    {
        LinearRgba[] output = [LinearRgba.FromStraight(1, 1, 1, 1)];
        CompositingLayer[] layers =
        [
            new(1, 1, new LinearRgba[1], Matrix3x2.CreateScale(0, 1))
        ];

        Assert.Throws<ArgumentException>(() => LinearCompositor.Compose(layers, output, 1, 1));
        Assert.Equal(LinearRgba.FromStraight(1, 1, 1, 1), output[0]);
    }

    [Fact]
    public void HoldoutAndScreenBlendUsePremultipliedLinearChannels()
    {
        LinearRgba[] basePixels = [LinearRgba.FromStraight(.2f, .4f, .6f, 1)];
        LinearRgba[] holdoutPixels = [LinearRgba.FromStraight(1, 1, 1, .5f)];
        CompositingLayer[] holdoutLayers =
        [
            new(1, 1, basePixels, Matrix3x2.Identity),
            new(1, 1, holdoutPixels, Matrix3x2.Identity, blendMode: CompositingBlendMode.Holdout)
        ];
        LinearRgba[] holdoutOutput = LinearCompositor.Compose(holdoutLayers, 1, 1);
        Assert.Equal(new LinearRgba(.1f, .2f, .3f, .5f), holdoutOutput[0]);

        LinearRgba[] sourcePixels = [LinearRgba.FromStraight(.5f, .5f, .5f, 1)];
        CompositingLayer[] screenLayers =
        [
            new(1, 1, basePixels, Matrix3x2.Identity),
            new(1, 1, sourcePixels, Matrix3x2.Identity, blendMode: CompositingBlendMode.Screen)
        ];
        LinearRgba[] screenOutput = LinearCompositor.Compose(screenLayers, 1, 1);
        Assert.InRange(screenOutput[0].R, .59999f, .60001f);
        Assert.InRange(screenOutput[0].G, .69999f, .70001f);
        Assert.InRange(screenOutput[0].B, .79999f, .80001f);
        Assert.Equal(1, screenOutput[0].A);
    }

    [Fact]
    public void RejectsSourceOutputAliasingBeforeClearingDestination()
    {
        LinearRgba[] pixels = [LinearRgba.FromStraight(.25f, .5f, .75f, 1)];
        CompositingLayer[] layers = [new(1, 1, pixels, Matrix3x2.Identity)];
        LinearRgba original = pixels[0];

        Assert.Throws<ArgumentException>(() => LinearCompositor.Compose(layers, pixels, 1, 1));
        Assert.Equal(original, pixels[0]);
    }
}

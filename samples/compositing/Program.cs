using System.Numerics;
using Aibou.Compositing;

LinearRgba[] background = [LinearRgba.FromStraight(0, 0, 1, 1)];
LinearRgba[] foreground = [LinearRgba.FromStraight(1, 0, 0, .5f)];
CompositingLayer[] layers =
[
    new(1, 1, background, Matrix3x2.Identity),
    new(1, 1, foreground, Matrix3x2.Identity)
];

CompositingPassGraph passes = new CompositingPassGraph().AddPass("Beauty", 1, 1, layers);
LinearRgba result = passes.ExportPass("Beauty")[0];
Console.WriteLine($"Beauty linear PM RGBA: {result.R:F2}, {result.G:F2}, {result.B:F2}, {result.A:F2}");

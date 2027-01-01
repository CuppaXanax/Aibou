// Measured front-plane curves in millimetres, adapted from Anime Pilot src/player/face.ts (MIT).
using Aibou.Rendering.Anime;
using System.Numerics;

namespace Pilot;

internal static class Features
{
    private static Vector2[] Ear(params Vector2[] points) => [.. points.Select(p => p + new Vector2(90, 1484.8f))];
    private static readonly Vector2[] Hollow = Ear(new(3.2f, 6.2f), new(.6f, 6.3f), new(-1.6f, 4.8f),
        new(-3.4f, 1.6f), new(-4.4f, -1.8f), new(-4.3f, -5.4f), new(-2.9f, -8.7f), new(-.5f, -11.3f),
        new(1.8f, -12.3f), new(4.5f, -12.9f), new(7.1f, -14.5f), new(9.4f, -16.5f));
    private static readonly Vector2[] Rise = Ear(new(10.7f, -12.1f), new(8.5f, -9.8f), new(5.7f, -7.1f),
        new(4.3f, -4.8f), new(4.5f, -2.7f), new(6, -.3f), new(7.6f, 2.1f), new(7.4f, 4.9f), new(6.2f, 8.5f),
        new(4, 12.2f), new(1.3f, 15.6f), new(-1.8f, 18.4f));
    private static readonly Vector2[] Fall = Ear(new(-1.8f, 18.4f), new(-4.5f, 17), new(-6.8f, 14.3f),
        new(-8.5f, 10.7f), new(-9.3f, 7.1f), new(-9.2f, 3.1f), new(-8.5f, 0));

    public static FaceDrawing Pose(FaceExpression expression)
    {
        List<(Vector2[], float, int)> strokes = [.. Drawing.Details];
        foreach (int side in new[] { -1, 1 })
        {
            if (expression.Slant.X * side < -.65f || expression.Closed > .65f || expression.Behind > .5f)
            {
                continue;
            }
            float lift = 3 * Math.Max(0, expression.Side * side) + expression.Smile;
            Vector2 Point(float x, float y) => new((Drawing.Eye.X + x) * side, Drawing.Eye.Y + y + lift);
            strokes.Add(([Point(8.8f, -10.8f), Point(10, -12.5f)], 1.2f, 0x2c1d1b));
            strokes.Add(([Point(11.7f, -9.4f), Point(13.5f, -10.8f)], 1.1f, 0x2c1d1b));
            strokes.Add(([Point(14.7f, -6.9f), Point(16.3f, -7.9f)], 1, 0x2c1d1b));
        }
        return Drawing with { Details = [.. strokes] };
    }

    public static readonly FaceDrawing Drawing = new(
        Origin: new(-76, 1410), Extent: new(190, 128), Eye: new(36.8f, 1489.2f),
        Iris: new(10.4f, 13.1f), Pupil: new(2.8f, 3.6f),
        Upper: [new(-14.8f, -2.2f), new(-14.6f, 0.0f), new(-13.3f, 2.0f), new(-10.9f, 3.9f), new(-7.8f, 5.6f), new(-4.2f, 7.1f), new(-0.2f, 7.9f), new(4.3f, 8.1f), new(8.7f, 7.5f), new(13.2f, 6.3f), new(16.8f, 4.9f), new(19.7f, 3.5f)],
        Lower: [new(19.7f, 3.5f), new(18.7f, 0.9f), new(17.9f, -1.8f), new(16.2f, -4.6f), new(14.1f, -7.1f), new(11.4f, -9.2f), new(8.3f, -10.6f), new(4.3f, -11.4f), new(-0.2f, -11.8f), new(-4.6f, -11.3f), new(-8.7f, -9.8f), new(-11.8f, -7.7f), new(-13.9f, -4.9f), new(-14.8f, -2.2f)],
        Lash: [new(-17.5f, -0.8f), new(-15.2f, 1.7f), new(-12.9f, 4.1f), new(-10.4f, 6.8f), new(-7.3f, 8.9f), new(-3.3f, 10.6f), new(0.7f, 11.6f), new(5.2f, 12.1f), new(9.6f, 12.1f), new(13.2f, 11.6f), new(16.3f, 10.5f), new(19.0f, 9.3f), new(22.1f, 7.7f), new(25.9f, 5.3f), new(25.9f, 5.3f), new(23.3f, 3.2f), new(21.2f, 0.7f), new(19.5f, -2.1f), new(17.9f, -4.5f), new(16.2f, -6.1f), new(17.1f, -3.8f), new(18.0f, -1.6f), new(18.8f, 0.9f), new(19.7f, 3.5f), new(19.7f, 3.5f), new(16.8f, 4.9f), new(13.2f, 6.3f), new(8.7f, 7.5f), new(4.3f, 8.1f), new(-0.2f, 7.9f), new(-4.2f, 7.1f), new(-7.8f, 5.6f), new(-10.9f, 3.9f), new(-13.6f, 2.2f), new(-15.7f, 0.5f), new(-17.5f, -1f)],
        Tufts: [
            [new(10.1f, 11.1f), new(12.8f, 11.6f), new(14.6f, 12.4f), new(16.1f, 13.8f)],
            [new(15.4f, 9.3f), new(17.7f, 9.7f), new(19.6f, 10.7f), new(21.4f, 12.4f)],
            [new(-8.4f, 7.2f), new(-11.8f, 5.5f), new(-14.6f, 3.8f), new(-17.2f, 2.4f)]],
        Crease: [new(5.6f, 14.8f), new(1.6f, 14.7f), new(-2.9f, 14.2f), new(-6.9f, 13.2f), new(-10.4f, 12.0f), new(-13.4f, 10.4f), new(-15.6f, 8.9f)],
        Brow: [new(17.9f, 1508.8f), new(21.4f, 1510.0f), new(25.9f, 1511.0f), new(30.4f, 1511.9f), new(35.7f, 1512.6f), new(41.1f, 1513.1f), new(46.4f, 1513.3f), new(51.8f, 1513.2f), new(57.1f, 1512.7f), new(60.7f, 1512.3f)],
        Mouth: [new(2.0f, 1434.2f), new(4.0f, 1434.5f), new(6.2f, 1434.5f), new(8.5f, 1434.2f), new(10.9f, 1433.5f)],
        Nose: [new(0.0f, 1466.6f), new(-1.4f, 1465.7f), new(-3.2f, 1462.9f), new(-3.8f, 1460.7f), new(-2.2f, 1458.7f), new(-0.7f, 1457.6f), new(0.1f, 1458.4f), new(0.2f, 1462.5f)],
        Colors: new(0x17131a, 0x1f1817, 0x51312c, 0xefbfb8, 0xfbfdff, 0xb9b8c8,
            0x101c35, 0x303f8c, 0x43549f, 0x628fe2, 0x8cc6f5, 0x1a1f3c, 0xffffff))
    {
        Details =
        [
            ([.. Rise, .. Fall], 0, 0xf0bfb5), ([.. Hollow, .. Rise], 0, 0xe2a7a0),
            (Rise, 1, 0x5b332b), (Hollow, .85f, 0x5b332b), (Fall, .75f, 0x5b332b),
            (Ear(new(2.7f, 12.5f), new(1.5f, 10.9f), new(-1.3f, 9.9f), new(-3.8f, 11), new(-4.7f, 13)), .7f, 0x5b332b)
        ]
    };
}

using System.Numerics;
using Aibou.Rendering;
using static System.Numerics.Matrix4x4;

namespace PocketDesk;

internal static class Desk
{
    public static Assembly CartridgeModel(Parts p, Cartridge cart)
    {
        var model = new Assembly(p.Scene);
        p.Parent = model;
        Vector3 gray = new(.44f, .435f, .416f);
        var plastic = p.Finish(gray);
        var edge = p.Finish(gray * .65f);
        var pcb = p.Finish(new(.018f, .065f, .052f));
        var gold = p.Finish(new(.94f, .532f, .124f), .31f, .74f);
        p.Block(plastic, 0, 0, .22f, 5.7f, .65f, 5.55f, .14f, .063f);
        p.Block(plastic, -.276f, 0, -2.84f, 5.148f, .65f, .72f, .1f, .052f);
        p.Block(plastic, -.276f, .31f, -2.44f, 5.11f, .031f, .36f);
        p.Block(edge, 0, .33f, .44f, 4.97f, .043f, 4.65f, .16f);
        p.Block(p.Sticker(cart.Label), 0, .357f, .44f, 4.82f, .023f, 4.51f, .12f, .009f);
        p.Block(edge, -.22f, .335f, -2.51f, 3.83f, .063f, .86f, .43f);
        p.Block(plastic, -.22f, .363f, -2.51f, 3.68f, .063f, .71f, .36f);
        p.Print("AIBOU  POCKET", gray, gray * .52f, -.22f, .401f, -2.51f, 2.98f, .33f);
        for (int i = 0; i < 5; i++)
        {
            p.Block(edge, -2.47f, .326f, -2.93f + i * .194f, .59f, .065f, .076f);
            p.Block(edge, 2.01f, .326f, -2.93f + i * .194f, .46f, .065f, .076f);
        }
        p.Block(pcb, 0, -.04f, 3.05f, 5.18f, .105f, .3f);
        for (int i = 0; i < 32; i++)
        {
            p.Block(gold, (i - 15.5f) * .153f, .018f, 3.086f, .115f, .021f, .218f);
        }

        p.Parent = null;
        return model;
    }

    public static void Furnish(Parts p, RendererSubsystem renderer, bool extra)
    {
        var scene = p.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = .83f;
        scene.BloomThreshold = 1.05f;
        scene.BloomIntensity = .15f;
        scene.SunLight.Direction = Vector3.Normalize(new(.64f, -1, .44f));
        scene.SunLight.Color = new(1, .808f, .612f);
        scene.SunLight.Intensity = 3.15f;
        scene.SunLight.CastsShadows = true;
        scene.Sky.IblIntensity = .26f;
        scene.Sky.Turbidity = 2.7f;
        scene.Camera.NearPlane = .15f;
        scene.Camera.FarPlane = 140;
        p.Block(p.Finish(Vector3.One, template: Finishes.Register(renderer, Finishes.Oak())),
            0, -1, 0, 160, 2, 160, 1, .24f);

        var ceramic = p.Finish(new(.81f, .78f, .64f), .28f);
        var coffee = p.Finish(new(.044f, .012f, .004f), .14f);
        var teal = p.Finish(new(.031f, .209f, .198f), .32f);
        var cork = p.Finish(new(.26f, .081f, .026f));
        var brass = p.Finish(new(.76f, .385f, .075f), .29f, .55f);
        var yellow = p.Finish(new(.93f, .361f, .01f));
        var charcoal = p.Finish(new(.015f, .021f, .029f));
        var coral = p.Finish(new(.82f, .129f, .089f));
        p.Local = CreateTranslation(-11, 0, -7.8f);
        p.Block(cork, 0, .16f, 0, 7, .32f, 7, 3.5f, .11f);
        p.Block(teal, 0, 2.48f, 0, 5.45f, 4.32f, 5.45f, 2.73f, .29f);
        p.Block(ceramic, 0, 4.61f, 0, 5.31f, .21f, 5.31f, 2.66f, .1f);
        p.Block(cork, 0, 4.712f, 0, 4.89f, .03f, 4.89f, 2.45f);
        p.Block(coffee, 0, 4.726f, 0, 4.75f, .03f, 4.75f, 2.38f);
        foreach (float y in new[] { 1.36f, 3.82f })
        {
            p.Block(teal, -3.32f, y, 0, 2.12f, .58f, .77f, .34f, .21f);
        }

        p.Block(teal, -4.11f, 2.6f, 0, .62f, 2.83f, .72f, .31f, .25f);
        if (!extra)
        {
            p.Local = CreateRotationY(-.27f) * CreateTranslation(-12.82f, 0, 5.42f);
            p.Block(charcoal, 0, .46f, 0, 8.98f, .92f, 11.92f, .48f, .143f);
            p.Block(ceramic, 0, .53f, 0, 8.83f, .82f, 11.61f, .4f, .11f);
            p.Block(teal, 0, 1, 0, 9, .14f, 12, .46f, .056f);
            p.Block(charcoal, 3.41f, 1.09f, 0, .39f, .059f, 12);
            p.Block(brass, .24f, 1.08f, -3, 3.81f, .03f, .054f);
            p.Print("FIELD NOTES", new(.031f, .209f, .198f), new(.93f, .63f, .24f), .24f, 1.078f, -3.64f, 3.82f, .5f);
        }
        p.Local = CreateRotationY(-.21f) * CreateTranslation(extra ? 14.5f : -6.48f, 0, 3.46f);
        p.Block(yellow, 0, .253f, 0, .5f, .5f, 9, .21f, .09f);
        p.Block(brass, 0, .25f, 4.26f, .53f, .53f, .81f, .13f, .088f);
        p.Block(coral, 0, .25f, 4.91f, .49f, .49f, .61f, .21f, .11f);
        for (int i = 0; i < 12; i++)
        {
            float w = .5f - i * .041f;
            p.Block(i < 8 ? ceramic : charcoal, 0, .25f, -4.5f - i * .082f, w, w, .092f);
        }
        p.Local = Identity;
    }
}

using System.Numerics;
using static System.MathF;

namespace PocketDesk;

internal static class AtomicPurple
{
    public static void Build(Parts p, Vector3 glass)
    {
        var resin = p.Finish(new(.28f, .071f, .36f), .24f, opacity: .41f);
        var rib = p.Finish(new(.21f, .049f, .28f), .25f);
        var post = p.Finish(new(.42f, .169f, .48f), .31f);
        var board = p.Finish(new(.028f, .087f, .107f));
        var shield = p.Finish(new(.365f, .34f, .426f), .46f, .27f);
        var solder = p.Finish(new(.63f, .59f, .47f), .37f, .46f);
        var chip = p.Finish(new(.014f, .01f, .025f));
        var trace = p.Finish(new(.079f, .192f, .182f), .52f);
        p.Block(resin, 0, 2.4f, 0, 9, 1.6f, 14.8f, .49f, .18f, curvedBase: true);
        p.Block(board, 0, 2.04f, -.03f, 8.29f, .17f, 14.05f, .41f, .04f, curvedBase: true);
        p.Block(shield, 0, 2.29f, -.77f, 7.88f, .29f, 9.48f, .27f);
        p.Block(shield, .12f, 2.23f, 4.7f, 3.36f, .23f, 3.86f, .3f);
        for (int side = -1; side <= 1; side += 2)
        {
            p.Block(rib, side * 4.24f, 2.44f, -.14f, .084f, 1.22f, 13.12f, .04f);
            p.Block(post, side * 3.92f, 2.52f, .31f, .187f, 1.02f, 1.47f, .063f);
        }
        for (int i = 0; i < 9; i++)
        {
            p.Block(trace, -3.85f + i * .244f, 2.143f, 5.16f, .055f, .031f, 2.21f);
            p.Block(solder, -3.85f + i * .244f, 2.2f, 6.16f, .118f, .09f, .13f);
        }
        p.Block(chip, -2.88f, 2.33f, 5.16f, 1.22f, .26f, 1.31f, .07f);
        for (int i = 0; i < 8; i++)
        {
            foreach (float x in new[] { -3.58f, -2.18f })
            {
                p.Block(solder, x, 2.24f, 4.64f + i * .15f, .29f, .16f, .063f);
            }
        }
        foreach (var (x, z) in new[] { (-3.9f, 3.78f), (-1.42f, 4.02f), (1.36f, 4.08f),
                     (3.83f, 3.5f), (-.54f, 2.47f), (2.01f, 1.4f), (.03f, 6.61f) })
        {
            p.Block(rib, x, 2.65f, z, .48f, .93f, .48f, .24f, .053f);
            p.Block(post, x, 3.11f, z, .36f, .054f, .36f, .18f);
            p.Block(chip, x, 3.139f, z, .168f, .024f, .168f, .084f);
            p.Block(solder, x, 3.154f, z, .10f, .018f, .10f, .05f);
        }

        p.Block(p.Finish(glass, .23f), 0, 3.236f, -3.33f, 8, .096f, 6.81f, .38f, .043f, curvedBase: true);
        p.Print("GAME BOY", glass, new(.83f), -.97f, 3.29f, -.96f, 2.52f, .47f, rough: .23f);
        Vector3[] inks = [new(.89f, .035f, .12f), new(.35f, .12f, .79f), new(.11f, .54f, .21f),
            new(.99f, .69f, .018f), new(.052f, .54f, .76f)];
        for (int i = 0; i < inks.Length; i++)
        {
            p.Print("COLOR"[i].ToString(), glass, inks[i], .56f + i * .378f, 3.29f, -.96f, .354f, .49f, rough: .23f);
        }
        p.Block(post, 0, 3.202f, .67f, 2.51f, .064f, .57f, .28f);
        p.Print("AIBOU", new(.42f, .169f, .48f), new(.7f, .44f, .74f), 0, 3.24f, .67f, 1.73f, .32f, rough: .31f);

        p.Block(chip, 2.69f, 2.52f, 5.43f, 2.77f, .63f, 2.77f, 1.4f, .11f);
        p.Block(shield, 2.69f, 2.86f, 5.43f, 2.51f, .08f, 2.51f, 1.26f);
        p.Block(chip, 2.69f, 2.91f, 5.43f, 1.61f, .049f, 1.61f, .81f);
        for (int ring = 0; ring <= 3; ring++)
        {
            int count = Math.Max(1, ring * 6);
            for (int i = 0; i < count; i++)
            {
                var (s, c) = SinCos((i + ring * .5f) * Tau / count);
                float x = 2.69f + .315f * ring * c, z = 5.43f + .315f * ring * s;
                p.Block(post, x, 3.202f, z, .244f, .042f, .244f, .122f);
                p.Block(chip, x, 3.223f, z, .149f, .016f, .149f, .075f);
            }
        }
    }
}

namespace Pilot;

internal static class Torso
{
    // Standing proportions adapted from Anime Pilot models/rig.ts (MIT): y, half width, half depth, centre z.
    public static readonly double[][] Sections =
    [
        [.818, .110, .075, .016], [.905, .137, .10, .011], [.967, .124, .084, .011], [1.04, .105, .072, .011],
        [1.11, .101, .076, .016], [1.165, .108, .084, .017], [1.21, .128, .111, .029], [1.26, .127, .105, .023],
        [1.318, .137, .073, -.002], [1.35, .13, .057, -.013], [1.365, .08, .05, -.017],
        [1.377, .047, .047, -.018], [1.427, .044, .045, -.017], [1.435, .044, .045, -.017]
    ];
}

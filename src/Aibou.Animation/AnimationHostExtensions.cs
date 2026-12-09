using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;

namespace Aibou.Animation;

public static class AnimationHostExtensions
{
    public static AibouHostBuilder AddAnimationSystem(this AibouHostBuilder builder)
    {
        builder.AddSubsystem(sp => new AnimationSubsystem(sp.GetRequiredService<IContentManager>()));
        builder.AddSingleton<IAnimationSystem>(sp => sp.GetRequiredService<AnimationSubsystem>());
        builder.AddSingleton<IDeformationProvider>(sp => sp.GetRequiredService<AnimationSubsystem>());
        return builder;
    }
}

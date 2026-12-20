using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;

namespace Aibou.Animation;

/// <summary>Host-builder extensions for registering the animation and deformation services.</summary>
public static class AnimationHostExtensions
{
    /// <summary>Adds animation system.</summary>
    public static AibouHostBuilder AddAnimationSystem(this AibouHostBuilder builder) =>
        AddAnimationSystem(builder, AnimationSubsystem.DefaultMaxInstances);

    /// <summary>Adds animation system with an explicit instance pool capacity.</summary>
    public static AibouHostBuilder AddAnimationSystem(this AibouHostBuilder builder, int maxInstances)
    {
        builder.AddSubsystem(sp => new AnimationSubsystem(sp.GetRequiredService<IContentManager>(), maxInstances));
        builder.AddSingleton<IAnimationSystem>(sp => sp.GetRequiredService<AnimationSubsystem>());
        builder.AddSingleton<IDeformationProvider>(sp => sp.GetRequiredService<AnimationSubsystem>());
        return builder;
    }
}

using System.Numerics;
using Aibou.World;

namespace Aibou.Navigation;

/// <summary>
/// Ergonomic extension methods connecting <see cref="Entity"/> instances to an <see cref="INavigationWorld"/>.
/// </summary>
public static class NavigationEntityExtensions
{
    /// <summary>
    /// Attaches a crowd navigation agent to <paramref name="entity"/> at its current world position.
    /// </summary>
    /// <param name="entity">Entity receiving the navigation agent.</param>
    /// <param name="navigation">Navigation world managing the crowd agent.</param>
    /// <param name="parameters">Agent locomotion and avoidance parameters.</param>
    /// <param name="syncRotationToVelocity">Whether to orient the entity transform along its horizontal velocity.</param>
    /// <returns>The created <see cref="NavAgentHandle"/>.</returns>
    public static NavAgentHandle AddNavAgent(
        this Entity entity,
        INavigationWorld navigation,
        in NavAgentParams parameters = default,
        bool syncRotationToVelocity = true)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        if (!entity.IsAlive)
        {
            throw new InvalidOperationException("Cannot attach a navigation agent to a dead or invalid entity.");
        }

        Vector3 position = entity.Position;
        NavAgentParams resolved = parameters.Radius <= 0f ? NavAgentParams.Default : parameters;
        NavAgentHandle handle = navigation.AddAgent(position, resolved);
        entity.Set(new NavAgentData(handle, syncRotationToVelocity));
        return handle;
    }

    /// <summary>Commands an entity's attached navigation agent to move toward <paramref name="target"/>.</summary>
    /// <param name="entity">Entity with a <see cref="NavAgentData"/> component.</param>
    /// <param name="navigation">Navigation world managing the agent.</param>
    /// <param name="target">World-space destination.</param>
    /// <returns><see langword="true"/> if the movement target was accepted.</returns>
    public static bool MoveTo(this Entity entity, INavigationWorld navigation, Vector3 target)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        if (!entity.IsAlive || !entity.Has<NavAgentData>())
        {
            return false;
        }

        ref readonly NavAgentData data = ref entity.GetRef<NavAgentData>();
        return data.Agent.IsValid && navigation.MoveTo(data.Agent, target);
    }

    /// <summary>Stops an entity's attached navigation agent.</summary>
    /// <param name="entity">Entity with a <see cref="NavAgentData"/> component.</param>
    /// <param name="navigation">Navigation world managing the agent.</param>
    /// <returns><see langword="true"/> if the agent was stopped.</returns>
    public static bool StopNavigation(this Entity entity, INavigationWorld navigation)
    {
        ArgumentNullException.ThrowIfNull(navigation);
        if (!entity.IsAlive || !entity.Has<NavAgentData>())
        {
            return false;
        }

        ref readonly NavAgentData data = ref entity.GetRef<NavAgentData>();
        return data.Agent.IsValid && navigation.StopAgent(data.Agent);
    }
}

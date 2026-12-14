namespace Aibou.Navigation;

/// <summary>Movement and local-avoidance parameters for a crowd navigation agent.</summary>
/// <param name="Radius">Agent collision radius in meters.</param>
/// <param name="Height">Agent height in meters.</param>
/// <param name="MaxAcceleration">Maximum horizontal acceleration in meters per second squared.</param>
/// <param name="MaxSpeed">Maximum horizontal movement speed in meters per second.</param>
/// <param name="CollisionQueryRange">Neighborhood query radius used for local obstacle avoidance, in meters.</param>
/// <param name="PathOptimizationRange">Look-ahead distance for path corridor visibility optimization, in meters.</param>
/// <param name="SeparationWeight">Weight controlling how strongly the agent pushes away from neighboring agents.</param>
/// <param name="AvoidanceQuality">Local avoidance sampling quality tier (0 = low, 3 = high).</param>
public readonly record struct NavAgentParams(
    float Radius = 0.6f,
    float Height = 2.0f,
    float MaxAcceleration = 8.0f,
    float MaxSpeed = 3.5f,
    float CollisionQueryRange = 7.2f,
    float PathOptimizationRange = 18.0f,
    float SeparationWeight = 2.0f,
    byte AvoidanceQuality = 3)
{
    /// <summary>Initializes a new <see cref="NavAgentParams"/> with standard humanoid crowd defaults.</summary>
    public NavAgentParams()
        : this(0.6f, 2.0f, 8.0f, 3.5f, 7.2f, 18.0f, 2.0f, 3)
    {
    }

    /// <summary>Gets standard humanoid crowd agent parameters.</summary>
    public static NavAgentParams Default => new();
}

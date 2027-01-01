namespace Aibou.Core.Hosting;

/// <summary>Describes how much state an <see cref="ISessionInspector"/> should write.</summary>
/// <param name="Components">Whether to include every component value, not only identity and placement.</param>
/// <param name="Entity">When set, limits output to entities with this exact name.</param>
public readonly record struct SessionInspectRequest(bool Components = false, string? Entity = null);

namespace Aibou.Core.Hosting;

/// <summary>One option a game is offering the player.</summary>
/// <param name="Id">A stable identifier, unique among the current choices. Recordings store it, so do not derive it from position or translated text.</param>
/// <param name="Text">The text shown to the player.</param>
public readonly record struct SessionChoice(string Id, string Text);

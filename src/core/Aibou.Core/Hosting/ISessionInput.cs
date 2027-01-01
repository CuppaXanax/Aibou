using System.Numerics;

namespace Aibou.Core.Hosting;

/// <summary>Drives a game's input devices from a live session.</summary>
public interface ISessionInput
{
    /// <summary>Reports whether <paramref name="name"/> identifies a key or button this input can hold.</summary>
    bool IsSupported(string name);
    /// <summary>Begins an input frame with exactly <paramref name="held"/> down and, when supplied, the pointer moved.</summary>
    void NextFrame(IReadOnlyList<string> held, Vector2? pointer);
}

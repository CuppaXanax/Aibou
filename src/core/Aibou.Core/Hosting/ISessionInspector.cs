using System.Text.Json;

namespace Aibou.Core.Hosting;

/// <summary>Contributes named state to <c>aibou inspect</c>. Register one for each part of a game worth reading from outside.</summary>
public interface ISessionInspector
{
    /// <summary>Gets the property name this state appears under. It must be unique within a game.</summary>
    string Name { get; }
    /// <summary>Writes exactly one JSON value describing current state. Called on the host thread between frames.</summary>
    void Write(Utf8JsonWriter writer, SessionInspectRequest request);
}

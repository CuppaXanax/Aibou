using System.Text.Json;
using Aibou.Core.Hosting;

namespace Aibou.Samples.GameApplication;

/// <summary>Shows the game's own state in <c>aibou inspect</c>. Add whatever helps you see what the game is doing.</summary>
public sealed class GameInspector(Game game) : ISessionInspector
{
    public string Name => "game";

    public void Write(Utf8JsonWriter writer, SessionInspectRequest request)
    {
        writer.WriteStartObject();
        writer.WriteNumber("playerX", game.Position.X);
        writer.WriteNumber("playerY", game.Position.Y);
        writer.WriteNumber("starX", game.StarPosition);
        writer.WriteNumber("score", game.Score);
        writer.WriteEndObject();
    }
}

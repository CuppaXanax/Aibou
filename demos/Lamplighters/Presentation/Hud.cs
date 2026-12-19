using System.Drawing;
using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Lamplighters.Game;
using Lamplighters.Players;

namespace Lamplighters.Presentation;

sealed class Hud(UiOverlayPass ui)
{
    private static readonly Color4 Ink = new(.025f, .035f, .055f, .92f);
    private static readonly Color4 White = new(.95f, .94f, .85f);
    private static readonly Color4 Gold = new(1f, .68f, .2f);
    private static readonly Color4 Disconnected = new(.38f, .4f, .42f);

    public void Draw(
        Players.Players players,
        Courtyard game,
        ScreenViewCollection views,
        uint width,
        uint height)
    {
        float scale = width / 1280f;
        ui.DpiScale = scale;
        if (players.ActivePlayers.Count == 0)
        {
            ui.ClearClipRect();
            Text(24, 24, "PRESS A / ENTER TO JOIN", Gold, 2f);
        }

        for (int i = 0; i < views.Count; i++)
        {
            ScreenView view = views[i];
            Rectangle clip = view.GetPixelRect(width, height);
            ui.SetClipRect(clip);
            float left = clip.Left / scale + 12f;
            float top = clip.Top / scale + 12f;
            Box(left, top, MathF.Max(120f, clip.Width / scale - 24f), 38f, Ink);
            if (players.SharedView)
            {
                for (int playerIndex = 0; playerIndex < players.ActivePlayers.Count; playerIndex++)
                {
                    PlayerState player = players.ActivePlayers[playerIndex];
                    DrawPlayer(player, left + 10f, top + 8f + playerIndex * 21f);
                }
            }
            else
            {
                DrawPlayer(players.ActivePlayers[i], left + 10f, top + 12f);
            }

        }

        ui.ClearClipRect();
        if (!players.SharedView && players.ActivePlayers.Count == 3)
        {
            RectangleF joinCard = SplitScreenLayouts.GetViewport(SplitScreenLayout.Four, 3);
            float cardLeft = width * joinCard.Left / scale;
            float cardTop = height * joinCard.Top / scale;
            Box(cardLeft, cardTop, width * joinCard.Width / scale, height * joinCard.Height / scale, Ink);
            Text(cardLeft + 26f, cardTop + 40f, "PRESS A / ENTER TO JOIN", Gold, 1.5f);
        }

        float logicalWidth = width / scale;
        Box(logicalWidth * .5f - 138f, 10f, 276f, 36f, Ink);
        Center(logicalWidth * .5f, 18f, $"TIME {MathF.Ceiling(game.RemainingSeconds):000}   TEAM {game.TeamScore:00}", White, 1.5f);
        if (game.ResultsVisible)
        {
            float y = height / scale * .36f;
            Box(logicalWidth * .5f - 230f, y - 14f, 460f, 48f + players.ActivePlayers.Count * 28f, Ink);
            Center(logicalWidth * .5f, y, "LAMPLIGHTERS / RESULTS", Gold, 2f);
            for (int i = 0; i < players.ActivePlayers.Count; i++)
            {
                PlayerState player = players.ActivePlayers[i];
                Center(logicalWidth * .5f, y + 34f + i * 27f, $"P{player.Slot}  {player.Color.ToString().ToUpperInvariant()}   {player.Score:00}", White, 1.5f);
            }

            Center(logicalWidth * .5f, y + 40f + players.ActivePlayers.Count * 27f, "PRESS INTERACT TO RESTART", Gold, 1.25f);
        }
    }

    private void DrawPlayer(PlayerState player, float x, float y)
    {
        Color4 color = player.ConnectionState == PlayerConnectionState.Disconnected
            ? Disconnected
            : PlayerTint(player.Color);
        Text(x, y, $"P{player.Slot} {player.Color.ToString().ToUpperInvariant()}  SCORE {player.Score:00}", color, 1.35f);
        if (player.ConnectionState == PlayerConnectionState.Disconnected)
        {
            int seconds = (int)MathF.Ceiling(Players.Players.DisconnectGraceSeconds - player.DisconnectElapsedSeconds);
            Text(x, y + 18f, $"RECONNECT CONTROLLER ({Math.Max(0, seconds)} S)", Disconnected, 1f);
        }
    }

    private void Box(float x, float y, float width, float height, Color4 color) =>
        ui.DrawRect(new Vector2(x, y), new Vector2(width, height), color);

    private void Text(float x, float y, string value, Color4 color, float scale) =>
        ui.DrawText(new Vector2(x, y), value, color, scale);

    private void Center(float centerX, float y, string value, Color4 color, float scale) =>
        Text(centerX - value.Length * 4f * scale, y, value, color, scale);

    private static Color4 PlayerTint(PlayerColor color) => color switch
    {
        PlayerColor.Amber => new Color4(1f, .62f, .12f),
        PlayerColor.Teal => new Color4(.1f, .9f, .78f),
        PlayerColor.Magenta => new Color4(.98f, .25f, .75f),
        PlayerColor.Lime => new Color4(.68f, .95f, .19f),
        _ => throw new ArgumentOutOfRangeException(nameof(color))
    };
}

using System.Drawing;
using System.Numerics;
using Aibou.Audio;
using Aibou.Rendering;
using Lamplighters.Game;
using Lamplighters.Players;

namespace Lamplighters.Presentation;

static class LayoutAndListeners
{
    public static void RebuildViews(
        ScreenViewCollection views,
        Players.Players players,
        Courtyard game,
        uint width,
        uint height)
    {
        if (players.ActivePlayers.Count == 0)
        {
            views.Clear();
            return;
        }

        int viewCount = players.SharedView ? 1 : players.ActivePlayers.Count;
        if (views.Count != viewCount)
        {
            views.Clear();
            for (int i = 0; i < viewCount; i++)
            {
                views.Add(CameraState.CreateDefault(width, height), SplitScreenLayouts.GetViewport(SplitScreenLayout.Single, 0));
            }
        }

        if (players.SharedView)
        {
            views.ApplyLayout(SplitScreenLayout.Single);
            ScreenView view = views[0];
            view.Camera = CreateSharedCamera(players, game, width, height, view.Viewport);
            return;
        }

        SplitScreenLayout layout = SplitScreenLayouts.ForPlayerCount(viewCount);
        views.ApplyLayout(layout);
        if (viewCount == 3)
        {
            views[0].Viewport = new RectangleF(0f, 0f, .5f, .5f);
            views[1].Viewport = new RectangleF(.5f, 0f, .5f, .5f);
            views[2].Viewport = new RectangleF(0f, .5f, .5f, .5f);
        }

        for (int i = 0; i < viewCount; i++)
        {
            PlayerState player = players.ActivePlayers[i];
            PlayerCharacter character = game.GetCharacter(player.Slot) ??
                throw new InvalidOperationException($"Player P{player.Slot} has no courtyard character.");
            views[i].Camera = CreateFollowCamera(character.Position, width, height, views[i].Viewport);
        }
    }

    public static int BuildListeners(
        Span<AudioListener> destination,
        ScreenViewCollection views,
        Players.Players players,
        Courtyard game)
    {
        if (players.ActivePlayers.Count == 0)
        {
            destination[0] = new AudioListener(new Vector3(0f, 14f, 0f), Quaternion.Identity);
            return 1;
        }

        if (players.SharedView)
        {
            CameraState camera = views[0].Camera;
            destination[0] = new AudioListener(camera.Position, Quaternion.Identity);
            return 1;
        }

        int count = players.ActivePlayers.Count;
        if (destination.Length < count)
        {
            throw new ArgumentException($"Listener destination must hold at least {count} entries.", nameof(destination));
        }

        for (int i = 0; i < count; i++)
        {
            PlayerCharacter character = game.GetCharacter(players.ActivePlayers[i].Slot) ??
                throw new InvalidOperationException("An active player has no courtyard character.");
            destination[i] = new AudioListener(
                new Vector3(character.Position.X, .8f, character.Position.Y),
                Quaternion.Identity);
        }

        return count;
    }

    public static bool FramesActiveCharacters(ScreenView view, Players.Players players, Courtyard game)
    {
        CameraState camera = view.Camera;
        camera.UpdateMatrices(0, false);
        foreach (PlayerState player in players.ActivePlayers)
        {
            PlayerCharacter character = game.GetCharacter(player.Slot) ??
                throw new InvalidOperationException("An active player has no courtyard character.");
            Vector4 clip = Vector4.Transform(new Vector4(character.Position.X, 0f, character.Position.Y, 1f),
                camera.UnjitteredViewProjectionMatrix);
            if (clip.W <= 0f || MathF.Abs(clip.X / clip.W) > 1f || MathF.Abs(clip.Y / clip.W) > 1f)
            {
                return false;
            }
        }

        return true;
    }

    private static CameraState CreateFollowCamera(Vector2 position, uint width, uint height, RectangleF viewport)
    {
        CameraState camera = CameraState.CreateDefault(
            PixelSize(width, viewport.Width),
            PixelSize(height, viewport.Height));
        camera.Position = new Vector3(position.X, 12f, position.Y);
        camera.Target = new Vector3(position.X, 0f, position.Y);
        camera.Up = new Vector3(0f, 0f, -1f);
        camera.FovYRadians = 1.05f;
        camera.NearPlane = .1f;
        camera.FarPlane = 80f;
        return camera;
    }

    private static CameraState CreateSharedCamera(
        Players.Players players,
        Courtyard game,
        uint width,
        uint height,
        RectangleF viewport)
    {
        Vector2 centroid = Vector2.Zero;
        foreach (PlayerState player in players.ActivePlayers)
        {
            PlayerCharacter character = game.GetCharacter(player.Slot) ??
                throw new InvalidOperationException("An active player has no courtyard character.");
            centroid += character.Position;
        }

        centroid /= players.ActivePlayers.Count;
        float maxX = 0f;
        float maxZ = 0f;
        foreach (PlayerState player in players.ActivePlayers)
        {
            Vector2 offset = game.GetCharacter(player.Slot)!.Position - centroid;
            maxX = MathF.Max(maxX, MathF.Abs(offset.X));
            maxZ = MathF.Max(maxZ, MathF.Abs(offset.Y));
        }

        float aspect = PixelSize(width, viewport.Width) / (float)PixelSize(height, viewport.Height);
        const float fieldOfView = .95f;
        float tangent = MathF.Tan(fieldOfView * .5f);
        float distance = Math.Clamp(MathF.Max(maxZ / tangent, maxX / (tangent * aspect)) * 1.35f, 9f, 28f);
        CameraState camera = CameraState.CreateDefault(
            PixelSize(width, viewport.Width),
            PixelSize(height, viewport.Height));
        camera.Position = new Vector3(centroid.X, distance, centroid.Y);
        camera.Target = new Vector3(centroid.X, 0f, centroid.Y);
        camera.Up = new Vector3(0f, 0f, -1f);
        camera.FovYRadians = fieldOfView;
        camera.NearPlane = .1f;
        camera.FarPlane = 80f;
        return camera;
    }

    private static uint PixelSize(uint fullSize, float normalizedSize) =>
        Math.Max(1u, (uint)MathF.Floor(fullSize * normalizedSize));
}

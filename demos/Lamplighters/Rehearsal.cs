using System.Numerics;
using Aibou.Audio;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Rendering;
using Lamplighters.Game;
using Lamplighters.Players;
using Lamplighters.Presentation;

namespace Lamplighters;

static class Rehearsal
{
    private const float DeltaTime = 1f / 60f;

    public static void Verify()
    {
        var source = new SimulatedInputState();
        var players = new Players.Players();
        var game = new Courtyard();
        var views = new ScreenViewCollection();

        source.PressKey(KeyCode.Enter);
        Frame(source, players, game, views);
        Require(players.ActivePlayers.Count == 1 &&
            players.GetPlayer(1) is { Color: PlayerColor.Amber }, "Keyboard Enter did not join amber P1.");
        Require(views.Count == 1, "One player did not receive one full-screen view.");
        source.ReleaseKey(KeyCode.Enter);
        Frame(source, players, game, views);

        SetPad(source, 0, GamepadButtons.A);
        Frame(source, players, game, views);
        Require(players.ActivePlayers.Count == 2 &&
            players.GetPlayer(2) is { Color: PlayerColor.Teal }, "Pad 0 did not join teal P2.");
        Require(views.Count == 2, "Two players did not receive two views.");
        for (int i = 0; i < 30; i++)
        {
            SetPad(source, 0, GamepadButtons.A);
            Frame(source, players, game, views);
        }

        Require(players.ActivePlayers.Count == 2, "Holding a join button created an additional player.");
        SetPad(source, 1, GamepadButtons.Start);
        Frame(source, players, game, views);
        Require(players.ActivePlayers.Count == 3 &&
            players.GetPlayer(3) is { Color: PlayerColor.Magenta }, "Pad 1 did not join magenta P3.");
        Require(views.Count == 3, "Three players did not receive three player views.");
        Require(views[0].Viewport == new System.Drawing.RectangleF(0f, 0f, .5f, .5f) &&
            views[1].Viewport == new System.Drawing.RectangleF(.5f, 0f, .5f, .5f) &&
            views[2].Viewport == new System.Drawing.RectangleF(0f, .5f, .5f, .5f),
            "The three-player layout did not leave the bottom-right join-card quadrant.");
        AssertListeners(views, players, game, 3);

        SetPad(source, 0, GamepadButtons.None);
        SetPad(source, 1, GamepadButtons.None);
        Frame(source, players, game, views);
        PressKey(source, KeyCode.E, players, game, views);
        Require(players.GetPlayer(1)?.Score == 1 && game.TeamScore == 1, "P1 did not light a lantern for one personal and team point.");
        SetPad(source, 0, GamepadButtons.A);
        Frame(source, players, game, views);
        SetPad(source, 0, GamepadButtons.None);
        Frame(source, players, game, views);
        Require(players.GetPlayer(2)?.Score == 1 && game.TeamScore == 2, "P2's personal state did not record its lantern.");

        Vector2[] plates = [game.Plates[0], game.Plates[1]];
        MovePadTo(0, 2, plates[0], source, players, game, views);
        MovePadTo(1, 3, plates[1], source, players, game, views);
        Require(game.GateOpen, "Two different players on the plates did not open the gate.");
        MovePadTo(1, 3, new Vector2(2.4f, -1.5f), source, players, game, views);
        Require(game.GateOpen, "The gate closed immediately when a player left a plate.");
        RunFrames(302, source, players, game, views);
        Require(!game.GateOpen, "The gate did not close after its five-second grace period.");

        MovePadTo(0, 2, game.PitPositions[0], source, players, game, views);
        PlayerCharacter fallen = game.GetCharacter(2) ??
            throw new InvalidOperationException("P2 has no character before falling.");
        Require(fallen.IsFalling, "P2 did not fall into the pit.");
        Vector2 savedSpawn = fallen.Spawn;
        int savedScore = players.GetPlayer(2)!.Score;
        RunFrames(120, source, players, game, views);
        PlayerCharacter respawned = game.GetCharacter(2) ??
            throw new InvalidOperationException("P2 has no character after respawning.");
        Require(!respawned.IsFalling && Vector2.DistanceSquared(respawned.Position, savedSpawn) < .001f,
            "P2 did not respawn at the original spawn after two seconds.");
        Require(players.GetPlayer(2)?.Slot == 2 && players.GetPlayer(2)?.Color == PlayerColor.Teal &&
            players.GetPlayer(2)?.Score == savedScore, "P2 identity or score did not survive pawn respawn.");

        Vector2 frozenPosition = respawned.Position;
        SetPad(source, 0, GamepadButtons.None, connected: false);
        Frame(source, players, game, views);
        Require(players.GetPlayer(2)?.ConnectionState == PlayerConnectionState.Disconnected,
            "Pad 0 disconnect did not mark P2 disconnected.");
        RunFrames(300, source, players, game, views);
        Require(Vector2.DistanceSquared(game.GetCharacter(2)!.Position, frozenPosition) < .001f,
            "A disconnected player's character did not remain frozen.");
        SetPad(source, 0, GamepadButtons.None, connected: true);
        Frame(source, players, game, views);
        Require(players.GetPlayer(2)?.ConnectionState == PlayerConnectionState.Connected &&
            players.GetPlayer(2)?.Slot == 2 && players.GetPlayer(2)?.Score == savedScore,
            "P2 did not reconnect with the same slot and score.");

        SetPad(source, 1, GamepadButtons.None, connected: false);
        Frame(source, players, game, views);
        RunFrames(660, source, players, game, views);
        Require(players.GetPlayer(3) is null && players.ActivePlayers.Count == 2,
            "P3 did not leave after the disconnect grace period.");
        Require(views.Count == 2, "The split layout did not rebuild after P3 left.");
        SetPad(source, 1, GamepadButtons.A, connected: true);
        Frame(source, players, game, views);
        Require(players.GetPlayer(3) is { Score: 0, Color: PlayerColor.Magenta },
            "Pad 1 did not rejoin in the lowest free slot with fresh score.");
        SetPad(source, 2, GamepadButtons.Start);
        Frame(source, players, game, views);
        Require(players.GetPlayer(4) is { Color: PlayerColor.Lime } && views.Count == 4,
            "Pad 2 did not join lime P4 with a four-view layout.");
        AssertListeners(views, players, game, 4);
        for (int i = 0; i < 60; i++)
        {
            SetPad(source, 2, GamepadButtons.Back);
            Frame(source, players, game, views);
        }

        Require(players.GetPlayer(4) is null && views.Count == 3, "Holding Back did not leave P4 after one second.");

        source.PressKey(KeyCode.F1);
        Frame(source, players, game, views);
        Require(players.SharedView && views.Count == 1, "Shared mode did not collapse to one view.");
        Require(LayoutAndListeners.FramesActiveCharacters(views[0], players, game),
            "The shared camera did not frame every active character.");
        AssertListeners(views, players, game, 1);
        source.ReleaseKey(KeyCode.F1);
        Frame(source, players, game, views);
        source.PressKey(KeyCode.F1);
        Frame(source, players, game, views);
        source.ReleaseKey(KeyCode.F1);
        Frame(source, players, game, views);
        Require(!players.SharedView && views.Count == 3, "Returning to split mode did not restore three views.");
        AssertListeners(views, players, game, 3);

        source.PressKey(KeyCode.Q);
        RunFrames(60, source, players, game, views);
        source.ReleaseKey(KeyCode.Q);
        Frame(source, players, game, views);
        Require(players.GetPlayer(1) is null, "Holding keyboard leave for one second did not free P1.");
        Require(players.GetPlayer(2)?.Slot == 2, "Leaving compacted the remaining player slots.");

        SetPad(source, 0, GamepadButtons.None);
        SetPad(source, 1, GamepadButtons.None);
        int clockFrames = 0;
        while (!game.ResultsVisible && clockFrames++ < 8000)
        {
            Frame(source, players, game, views);
        }

        Require(game.ResultsVisible, "The round clock did not reach the results state.");
        SetPad(source, 0, GamepadButtons.A);
        Frame(source, players, game, views);
        Require(!game.ResultsVisible && players.ActivePlayers.Count == 2 &&
            players.GetPlayer(2)?.Score == 0 && players.GetPlayer(3)?.Score == 0 &&
            game.TeamScore == 0, "Restart did not preserve the roster and reset all scores.");

        Console.WriteLine("Rehearsal passed: join/layout, held join, scoring, co-op gate, respawn, disconnect grace/reconnect, shared framing/listeners, stable leave slots, round restart.");
    }

    private static void Frame(
        SimulatedInputState source,
        Players.Players players,
        Courtyard game,
        ScreenViewCollection views)
    {
        players.Update(source, DeltaTime);
        game.Step(DeltaTime, players.Commands, players);
        LayoutAndListeners.RebuildViews(views, players, game, 1280, 720);
        source.NextFrame();
    }

    private static void RunFrames(
        int count,
        SimulatedInputState source,
        Players.Players players,
        Courtyard game,
        ScreenViewCollection views)
    {
        for (int i = 0; i < count; i++)
        {
            Frame(source, players, game, views);
        }
    }

    private static void PressKey(
        SimulatedInputState source,
        KeyCode key,
        Players.Players players,
        Courtyard game,
        ScreenViewCollection views)
    {
        source.PressKey(key);
        Frame(source, players, game, views);
        source.ReleaseKey(key);
        Frame(source, players, game, views);
    }

    private static void MovePadTo(
        int pad,
        int slot,
        Vector2 destination,
        SimulatedInputState source,
        Players.Players players,
        Courtyard game,
        ScreenViewCollection views)
    {
        for (int i = 0; i < 1200; i++)
        {
            PlayerCharacter character = game.GetCharacter(slot) ??
                throw new InvalidOperationException($"P{slot} lost its character during movement.");
            if (character.IsFalling)
            {
                break;
            }

            Vector2 delta = destination - character.Position;
            if (delta.LengthSquared() < .035f)
            {
                break;
            }

            SetPad(source, pad, GamepadButtons.None, Vector2.Normalize(delta));
            Frame(source, players, game, views);
        }

        SetPad(source, pad, GamepadButtons.None);
        Frame(source, players, game, views);
    }

    private static void SetPad(
        SimulatedInputState source,
        int index,
        GamepadButtons buttons,
        Vector2 leftStick = default,
        bool connected = true) =>
        source.SetGamepad(index, new GamepadState(connected, leftStick, Vector2.Zero, 0f, 0f, buttons));

    private static void AssertListeners(
        ScreenViewCollection views,
        Players.Players players,
        Courtyard game,
        int expected)
    {
        var listeners = new AudioListener[4];
        int actual = LayoutAndListeners.BuildListeners(listeners, views, players, game);
        Require(actual == expected, $"Expected {expected} audio listeners, received {actual}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}

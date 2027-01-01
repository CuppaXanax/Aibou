# Drive a running game from the command line

`aibou play` starts a game paused. Other commands then step it, show its state,
answer its choices and save its picture. People, scripts and coding agents use
the same commands. [ADR-0039](adr/ADR-0039-live-game-sessions.md) explains the
design.

```text
aibou play --project src\Moonlight.Windows\Moonlight.Windows.csproj
aibou advance --until-choice
aibou inspect
aibou choose 2
aibou advance --frames 30 --hold Right,Space
aibou capture --output bedroom.png
aibou stop
```

In a generated game, write `dotnet tool run aibou --` in place of `aibou`.

## Commands

| Command | What it does |
|---|---|
| `play` | Builds the game and starts it paused at frame 0, without a window. Arguments after `--` go to the game. |
| `advance --frames N` | Runs N frames, one by default. |
| `advance --until-choice` | Runs until the game offers a choice. Fails after 3600 frames unless `--frames` sets another limit. |
| `inspect` | Shows the frame, time, seed, pending choices, entity names and positions, and the game's own state. |
| `choose 2`, `choose --id leave` | Picks a pending choice. |
| `capture --output x.png` | Saves the last rendered frame. |
| `stop` | Ends the game, interrupting a running `advance`. |

- `--hold` holds keys or mouse buttons for exactly the frames being advanced.
  Names are `KeyCode` names, `MouseLeft`, `MouseRight` and `MouseMiddle`.
- `--pointer x,y` moves the pointer. It stays there until moved again.
- `inspect --components` adds every component field. `--entity Moira` limits the
  output to entities with that name.
- `--session <name>` runs several games side by side.
- `play --software` renders on the CPU.

Session mode runs on Windows and Linux. It does not run in the browser, and it
cannot inject gamepad input.

## Show your game's state

Games that call `AddWorld()` get entity output for free. To show anything else,
register an inspector:

```csharp
public sealed class StoryInspector(Story story) : ISessionInspector
{
    public string Name => "story";

    public void Write(Utf8JsonWriter writer, SessionInspectRequest request)
    {
        writer.WriteStartObject();
        writer.WriteString("scene", story.SceneName);
        writer.WriteEndObject();
    }
}

builder.AddSingleton<ISessionInspector>(new StoryInspector(story));
```

Actors' own fields are not included in `--components`. Expose them this way.

## Offer choices

`choose` and `--until-choice` need one `ISessionChoices`:

```csharp
public sealed class StoryChoices(Story story) : ISessionChoices
{
    public IReadOnlyList<SessionChoice> Current => story.PendingChoices;

    public void Choose(int index) => story.Pick(index);
}

builder.AddSingleton<ISessionChoices>(new StoryChoices(story));
```

Return an empty list while the game is not waiting. Remove the answered choices
before `Choose` returns. Keep each choice's `Id` stable, because recordings
store it.

## Repeat a run

Every session frame advances simulated time by the configured fixed step. For
random numbers, use the `SimulationRandom` service instead of `Random.Shared`:

```csharp
var random = services.GetRequiredService<SimulationRandom>();
```

A session's seed is 1 unless you pass `play --seed 42`. The seed also works on
a normal launch with `--aibou-seed 42`.

```text
aibou play --record run.json
aibou play --replay run.json
```

A recording holds the seed, held inputs, pointer moves and choices. It is saved
after every command, so it survives a crash. A replay starts paused too: use
`advance` to move through it. You can take over once it finishes.

Replays drift if the game reads the wall clock, uses other randomness, or
depends on when background loading finishes. The engine notices drift only when
a recorded choice is not on offer (`replay_diverged`). Recordings come from
sessions; ordinary play in a window is not recorded.

## Read results from a program

Every command accepts `--json`. It prints one JSON object to standard output and
exits with 0 on success or 1 on failure:

```json
{"ok":true,"frame":30,"timeSeconds":0.5,"framesAdvanced":30,"stoppedBy":"choice","choices":[{"number":1,"id":"ask","text":"Ask"}]}
```

```json
{"ok":false,"error":{"code":"game_exception","message":"The game threw during frame 90: Missing portrait.","frame":90,"exception":{"type":"System.IO.FileNotFoundException","message":"Missing portrait.","context":[],"asset":"moira.png","file":"C:\\Moonlight\\Story.cs","line":28,"stack":[]}}}
```

- `code` is stable; use it rather than `message`. `hint`, when present, says
  what to do next.
- `asset` appears when the game threw a `FileNotFoundException` that names a
  file. `file` and `line` need debug symbols.
- `build_failed` lists compiler errors in `diagnostics`, each with `file`,
  `line`, `column`, `code` and `message`.
- `start_failed` includes the last lines of the game's output. `play` prints the
  path of the full log.

After a crash the game stays up so you can `inspect` it. Then `stop` it.

## Security

A game listens only when started with `--aibou-run session`, which `aibou play`
does for you. It uses a named pipe that only your user account on this machine
can open. Nothing listens on the network.

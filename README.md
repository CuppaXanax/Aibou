<h1 align="center">
  <img src="docs/brand/aibou.png" width="390" alt="aibou"><br>
  <sub><em>Your partner for making games.</em></sub>
</h1>

<p align="center"><strong>A .NET 11 game engine focused on performance and end-to-end authoring in C#</strong><br>
Code-first: modern rendering, shaders, physics, animation, VFX, networking, and cinematics as composable <code>dotnet</code> libraries.</p>

<p align="center"><img src="docs/brand/tea.webp" width="800" alt="Sweet Roll watches a butterfly land on their head during tea in the rose garden."><br>
<sub>Animated in C# using <a href="src/animation/Aibou.Animation.Vector">Aibou.Animation.Vector</a></sub></p>

<p align="center"><a href="#run-the-starter-game">Try the starter</a> · <a href="docs/jam.md">Make a game</a> · <a href="#benchmarks">Benchmarks</a> · <a href="docs/roadmap.md">Roadmap</a></p>

An Aibou game is an ordinary .NET project. Open it in your editor, run it with `dotnet` and put it in Git. You can also use the modelling and animation tools on their own to export a 3D model or render a film.

## Demos

| [ClayFace](demos/Aibou.ClayFace) | [Bellhop](demos/Bellhop) |
| --- | --- |
| ![A clay nose stretches to follow the mouse and springs back when released.](docs/brand/clayface.webp) | ![Pip hops between bells and dodges alarms in Hotel Hush.](docs/brand/bellhop.webp) |
| Drag the nose and let go. [One C# function](demos/Aibou.ClayFace/Face.cs) tells the CPU where you clicked and the GPU which surface to draw. | Ring the bells, collect the mail and silence the alarms. Pip, the playable desk bell, is [built from parts in C#](demos/Bellhop/Puppet.cs). |

### [Pocket Desk](demos/Aibou.PocketDesk)

<p align="center"><img src="docs/brand/pocket-desk.webp" width="768" alt="A cartridge slides into the handheld on the desk. The camera moves in to show Tide Run playing on the LCD, then pulls back."></p>

Pick a cartridge and press **Tab** to move in for a closer look. The handheld runs two [original games](demos/Aibou.PocketDesk/Games) on an emulated Game Boy. In *Tide Run*, hold **Z** to rise and release it to dive.

## Benchmarks

| [200,000 ships](tests/Aibou.Benchmarks/EveFleetBenchmarkRunner.cs) | [100 Moiras](tests/Aibou.Benchmarks/AnimeCrowdBenchmarkRunner.cs) |
| --- | --- |
| ![The camera dives through the fleet, passes between orbiting ships and rises above the far side.](docs/brand/fleet.webp) | ![A close-up of Moira and her rabbit pulls back to reveal a ten-by-ten crowd.](docs/brand/moira.webp) |
| The GPU updates the orbits and selects the level of detail for each visible ship. **448 FPS** estimated throughput from the fixed camera, 2.23 ms average GPU time. | **137 FPS** estimated throughput with 100 instances of a 333-joint VRM character. CPU work averaged 7.32 ms and GPU time averaged 7.20 ms. |

Both runs used Direct3D 12 at 1920 × 1080 on a GeForce RTX 2080 Ti. We measured 60 frames after 35 warmup frames, with zero dropped draws. The five 3D previews are encoded at 60 FPS.

On a separate 480-frame flight through the fleet, GPU time averaged **2.02 ms** and reached **2.63 ms at the 99th percentile**. The flight used all four levels of detail with no dropped draws. We timed the route without recording.

[Run the fleet benchmark](docs/performance-baseline.md) with the four included ship models. The crowd clip uses a private VRM with duplicate skins consolidated, custom toon materials, character animation and a scripted camera move. The stock benchmark uses a different avatar.

## Run the starter game

On Windows 11, follow the [source setup guide](docs/dev-onboarding.md), then run [Cornflower Hop](samples/Aibou.Samples.GameApplication/Program.cs) from the repository root.

```powershell
dotnet watch --project samples/Aibou.Samples.GameApplication run
```

Try changing the jump velocity from `240` to `300` in [Game.cs](templates/Jam/Game.cs). That’s the same file you get when you [create a game from the template](docs/jam.md). The guide covers building the local packages, creating a project and packaging the game as a ZIP.

## Working on the engine

Aibou is in development. Check the [capability matrix](docs/capability-matrix.md) for platform support and the [roadmap](docs/roadmap.md) for work in progress.

- [Writing C# for the CPU and GPU](docs/csharp-authoring.md)
- [How the engine fits together](docs/architecture.md)
- [Game loop, content pipeline, profiling and tests](docs/engine-guide.md)

## Licence

Aibou is licensed under [Apache 2.0](LICENSE). [Third-party components](THIRD-PARTY-NOTICES.md) retain their own licences.

<img align="center" width="400" src="docs/brand/marshmallow-seal.png" alt="Official Marshmallow Person Seal of Authenticity">

<h1 align="center">
  <img src="docs/brand/aibou.png" width="390" alt="aibou"><br>
  <sub><em>Your partner for making games.</em></sub>
</h1>

<p align="center"><strong>A .NET 11 game engine focused on performance and end-to-end authoring in C#</strong><br>
Code-first: modern rendering, shaders, physics, animation, VFX, networking, and cinematics as composable <code>dotnet</code> libraries.</p>

<p align="center"><img src="docs/brand/tea.webp" width="800" alt="Sweet Roll watches a butterfly land on their head during tea in the rose garden."><br>
<sub>Animated in C# using <a href="src/animation/Aibou.Animation.Vector">Aibou.Animation.Vector</a></sub></p>

<p align="center"><a href="#run-the-starter-game">Try the starter</a> · <a href="docs/jam.md">Make a game</a> · <a href="#benchmarks">Benchmarks</a> · <a href="docs/roadmap.md">Roadmap</a></p>

Welcome! An Aibou game is an ordinary .NET project that you can open in your favourite editor, run with `dotnet` and keep in Git alongside the rest of your work. The modelling and animation tools also stand on their own, whether you want to export a 3D model or render a film.

## Demos

| [ClayFace](demos/Aibou.ClayFace) | [Bellhop](demos/Bellhop) |
| --- | --- |
| ![A clay nose stretches to follow the mouse and springs back when released.](docs/brand/clayface.webp) | ![Pip hops between bells and dodges alarms in Hotel Hush.](docs/brand/bellhop.webp) |
| Drag the nose, let go and watch it spring back. [One C# function](demos/Aibou.ClayFace/Face.cs) tells the CPU where you clicked and the GPU which surface to draw. | Ring the bells, collect the mail and silence the alarms as Pip, a playable desk bell [built from parts in C#](demos/Bellhop/Puppet.cs). |

### [Pocket Desk](demos/Aibou.PocketDesk)

<p align="center"><img src="docs/brand/pocket-desk.webp" width="768" alt="A cartridge slides into the handheld on the desk. The camera moves in to show Tide Run playing on the LCD, then pulls back."></p>

Pick a cartridge, then press **Tab** to lean in for a closer look at the handheld, which runs two [original games](demos/Aibou.PocketDesk/src/Aibou.PocketDesk.Game/Games) on an emulated Game Boy. In *Tide Run*, hold **Z** to rise and release it to sink.

## Benchmarks

| [200,000 ships](tests/Aibou.Benchmarks/EveFleetBenchmarkRunner.cs) | [100 Moiras](tests/Aibou.Benchmarks/AnimeCrowdBenchmarkRunner.cs) |
| --- | --- |
| ![The camera dives through the fleet, passes between orbiting ships and rises above the far side.](docs/brand/fleet.webp) | ![A close-up of Moira and her rabbit pulls back to reveal a ten-by-ten crowd.](docs/brand/moira.webp) |
| The GPU updates the orbits and selects the level of detail for each visible ship, reaching an estimated **448 FPS** from the fixed camera with an average GPU time of 2.23 ms. | A crowd of 100 instances of a 333-joint VRM character runs at an estimated **137 FPS**, averaging 7.32 ms of CPU work and 7.20 ms of GPU time. |

Both benchmarks ran on Direct3D 12 at 1920 × 1080 on a GeForce RTX 2080 Ti, with 60 frames measured after a 35-frame warmup and zero dropped draws. The five 3D previews on this page are encoded at 60 FPS.

A separate 480-frame flight takes the camera through the fleet and exercises all four levels of detail, averaging **2.02 ms** of GPU time and **2.63 ms at the 99th percentile** with zero dropped draws.

You can [run the fleet benchmark](docs/performance-baseline.md) yourself with the four included ship models. The crowd clip features a private VRM with consolidated duplicate skins, custom toon materials, character animation and a scripted camera move, while the stock crowd benchmark uses a different avatar.

## Run the starter game

*Cornflower Hop* is a small [starter game](samples/Aibou.Samples.GameApplication/Program.cs) about jumping for stars, and a friendly place to make your first change. On Windows 11, follow the [source setup guide](docs/dev-onboarding.md), then start the game from the repository root:

```powershell
dotnet watch --project samples/Aibou.Samples.GameApplication run
```

With the game running, open [Game.cs](samples/Aibou.Samples.GameApplication/Game.cs) and change the jump velocity from `240` to `300` to give the player a higher hop. The project template starts you off with the same gameplay code, and the [game guide](docs/jam.md) walks you through building the local packages, creating your own project and packaging the finished game as a ZIP.

## Working on the engine

Aibou is in active development, and the [capability matrix](docs/capability-matrix.md) and [roadmap](docs/roadmap.md) cover current platform support and the work in progress. If you’d like to explore the engine itself, these guides are a good place to start:

- [Writing C# for the CPU and GPU](docs/csharp-authoring.md)
- [How the engine fits together](docs/architecture.md)
- [Game loop, content pipeline, profiling and tests](docs/engine-guide.md)

## Licence

Aibou is licensed under [Apache 2.0](LICENSE). [Third-party components](THIRD-PARTY-NOTICES.md) retain their own licences.

<img align="center" width="400" src="docs/brand/marshmallow-seal.png" alt="Official Marshmallow Person Seal of Authenticity">

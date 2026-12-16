# AIBOU PLAYGROUND v2 • Aoba Court

**The sky is not a kill plane. It's the second floor.**

One bright afternoon. Two apartment towers. A perfectly respectable playground until you strap a thruster to a steel beam, tether a cat-eared dummy to it and open a shortcut through the floor. Watch the landing from the other end of the portal. Missed? Hit **Z**. The next ridiculous idea is one click away.

## Take the stage

From the repository root on Windows 10+ with the repo's .NET 11 SDK and a D3D12 adapter:

```powershell
dotnet run -c Release --project demos\Aibou.Playground\Aibou.Playground.csproj
```

No download or separate cooking step. This single-player sandbox generates its courtyard, toy models, graphs, industrial UI, effects and radio. The four optional VRMs load from the repository's `assets` directory; a missing avatar falls back to the procedural mannequin.

**What's new:** look straight through the glowing oval and watch a ragdoll arrive from the other side. Get right up against a wall without losing the tool in your hands. Sprint through the orchard and the trees now stop you. Drag the window to any shape; the HUD and catalog follow. Presentation is uncapped by default (`FREE`); press F4 for `SYNC`. The HUD measures real elapsed frames, not the simulation's 120 Hz tick rate. DXGI allows tearing where supported; VRR also depends on display and OS settings.

- **Aoba Court:** salmon and turquoise brick apartments, enterable floors and rooftop lift pads, blossom lanes, grassy lawns, a rippling ornamental pool, dark and white test rooms, ramps and hinged seesaws. Warm sun, four shadow cascades, GTAO, MToon and PBR, Nintendo grading, bloom, FXAA and ink edges.
- **Real Jolt toys:** 24 staged props including two six-body articulated dummies. Grab an arm, swing the rest, freeze the pose, or lift the whole thing with balloons. Alongside crates, steel beams, barrels, jelly slimes and giant orbs, the second catalog row offers **Mannequin, Seed-san, Orion, VRoid F and VRoid M**. Each VRM has its own physics-driven skin palette.
- **Five animated tools:** cyan precision handling, gold pull-and-punt with hitstop, two-way see-through momentum gates, contraption building and a rapid-fire chaos launcher. Hot barrels start chain reactions.
- **A pocket workshop:** a paused catalog, undo for spawns/attachments/links, cleanup, HUD hints, XInput and keyboard/mouse. Hear the hum, jet wash, impact thuds, portal chimes and a switchable synth loop.

## Controls

| Action | Keyboard + mouse | XInput |
|---|---|---|
| Move / look | WASD / mouse | Left / right stick |
| Sprint / jump | Hold Shift / Space | Hold left stick click / A |
| Toggle noclip; rise / descend | V; Space / Ctrl | Y; A / B |
| Ride a glowing tower pad to the next floor; roof loops to lobby | E | Right stick click |
| Equip; previous / next | 1–5; wheel up / down | LB / RB |
| **1 • Phys** grab and drag / freeze or thaw | Hold LMB / RMB | Hold RT / LT |
| While holding: push / pull; rotate | Wheel up / down; hold E + mouse | LB / RB; hold right stick click + aim |
| **2 • Gravity** pull and hover / super-punt | Hold RMB / LMB | Hold LT / RT |
| **3 • Portals** blue / orange; clear both | LMB / RMB; R | RT / LT; X |
| **4 • Tool Gun** cycle mode / apply / cancel pending link | R / LMB / RMB | X / RT / LT |
| Toggle all attached thrusters | T | D-pad up |
| Pop a balloon with any tool | Aim at balloon + LMB | Aim + RT |
| **5 • Chaos** launch bouncing slime / armed barrel | Hold LMB / RMB | Hold RT / LT |
| Open / close paused catalog | Q | Start |
| Pick prop or equip build mode; dismiss | Mouse + click; Esc | D-pad + A; B |
| Undo / clean all props and gates | Z / C | D-pad down / Back |
| Toggle synth radio | M | D-pad left |
| Toggle uncapped / synchronized presentation | F4 | — |
| Quit outside menu | Esc | Back + Start |

**Try this:** use Q to drop a crate in open space. Choose **Thruster** and click its near face; exhaust points toward you. Press T. **Balloon** adds lift; **Tether** locks the distance between two clicked bodies but lets them spin. **Remover** vaporizes the selected prop. **Duplicate** spawns a fresh copy of its type, not a whole assembly. Z undoes additions, not destruction. C clears even the staged toys; relaunch to reset the full scene.

For a gate run, aim at the middle of an unobstructed wall, ramp or floor. Leave room for the whole ellipse. An unpaired gate swirls; complete the pair to see the live, perspective-correct exit scene inside each oval. Jump or drop into a floor gate; a resting object doesn't teleport just because you paint beneath it. Use an open exit, especially for long builds.

**Try a half-crate:** put both gates side by side on a long wall. Hold a crate with **1 + LMB** and nudge it into the blue gate with **Shift + wheel** (gamepad: hold left stick click while tapping the bumpers). Watch the orange end emerge. Keep holding to push it all the way through, rotate it with **E + mouse**, or pull it back without re-grabbing.

## Checks and captures

```powershell
$demo = 'demos\Aibou.Playground\Aibou.Playground.csproj'
dotnet build $demo -c Release
dotnet run -c Release --project $demo -- --rehearse
dotnet run -c Release --project $demo -- --smoke
dotnet run -c Release --project $demo -- --smoke --window
dotnet run -c Release --project $demo -- --smoke --capture
dotnet test tests\Aibou.UnitTests\Aibou.UnitTests.csproj -c Release --filter "NoRawShadersGuardrailTests|AibouAnalyzersTests|AssemblyLayeringGuardrailTests"
```

`--rehearse` runs the actual controller, tools and Jolt world without audio, graphics or a window. Offscreen smoke checks six compositions, portal and viewmodel pixels, the emerging crate face, and skin palette submissions. `--window` presents instead of reading back and switches from 1280×720 to 1024×768 and back while exercising both presentation intervals. `--capture` additionally saves `roof.png`, `portal.png`, `straddle.png`, `wall.png`, `rigs.png` and `catalog.png` beside the executable under the demo's ignored `bin` tree. Add `--software` to request a software adapter.

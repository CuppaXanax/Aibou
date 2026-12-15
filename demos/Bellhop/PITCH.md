# BELLHOP! — The Last Wake-Up Call

**You have one minute until midnight. Steal it from the clock.**

The Hotel Hush only rents rooms to ghosts. Tonight is their last checkout. Page, a rabbit in a hat two sizes too small, wants one more song with someone who never came home. Pip, the talking service bell, has agreed to be thrown across the lobby. He insists he's insured.

**A pinball ghost story • one player • Windows / D3D12**

## The stage pitch

- **Your sidekick is the ball.** Bank Pip off the brass rails, recall him through a spray of sparks, then tap on the gold catch to double the base hit. The same gesture rings for service and picks a fight with time.
- **Your receipt changes the show.** Comp the guests and two borrowed hearts beat beside yours. Charge double and Pip turns the extra pay into damage. The manager remembers. So does the cat.
- **The floor is an instrument.** Run along the front keys for an impromptu solo. When Sir Ten O'Clock locks the music, land three jumps in order to get the melody back. Watch his hat and jump the spreading pink chime.
- **A wrong note can be a signature.** Three floating letters hide another ending. The gilded lobby, animated cast, marquee, two arrangements of an original waltz and every sound effect are generated locally. No asset download.

## Take the stage

From the repository root with the repo's .NET SDK, on Windows 10+:

```powershell
dotnet run -c Release --project demos\Bellhop\Bellhop.csproj
```

| Action | Keyboard + mouse | XInput pad 1 |
| --- | --- | --- |
| Check in, advance, comp rooms, retry act | Enter | A |
| Charge double / choose Double Time after winning | F | Y |
| Move | WASD / arrows | Left stick |
| Aim | Cursor over the target | Right stick; release to auto-aim |
| Toss / recall / keep tossing | Left click / tap again / hold | X or RT |
| Auto-aim toss | J | X or RT with right stick neutral |
| Hop | Space | A |
| Dash in movement direction, otherwise toward aim | Right click / Shift | B or RB |
| Pause / resume | P | Start |
| Sound | M | Y during play or pause |
| Restart shift | R | Back |
| Quit | Esc | Back + Start |

**Act I.** Ring the three brass bells twice each, or bank for bonus damage. Hop through the envelopes that appear opposite the freed guests. They stay available through the boss. Each restores one heart.

**Act II.** Settle the bill. Silence the three roaming alarms. Dash through red sparks or erase them with Pip, even on his return. Keep scoring within 2.65 seconds to build your tip multiplier. Tap toss just as Pip returns instead of holding it for a powered throw.

**Act III.** Break Sir Ten O'Clock's dial. At each shield, jump and **land** on the piano tile under the gold arrow, three times. The keys move, not the goal: find that last note. Lose your hearts? Retry just the act. Win? Try Double Time for faster clocks, denser attacks and twice the tips. Records last for this session.

## Booth checks

Append `-- --rehearse` to run deterministic input, route, secret, retry and encore checks without graphics. `-- --smoke` samples the whole show through offscreen D3D12, checks image readback and exits. `-- --smoke --window` exercises the real window and swap chain and exits. `-- --software` requests the software adapter for ordinary play.

# Marshall the Marshmallow

Run the demo from the Aibou root on Windows with Direct3D 12 and the repository SDK installed.

```powershell
dotnet run -c Release --project demos/Aibou.Marshall
```

The head builds first. After the clay reveal Marshall grows a body, waves and jumps.

| Control | Action |
| --- | --- |
| **B** | Switch between the original head and full body. Hiding the body also hides the rig. |
| **R** | Toggle the rig overlay in full-body mode. |
| **Left drag** with rig visible | Guide the blue wrist control on the right side of the screen. The target stays within the arm's reach. |
| **Left click** with rig hidden | Bounce Marshall by hitting his surface. |
| **Move pointer** | Turn Marshall to see how the light catches the fingerprints. |
| **Space** | Replay the reveal and wave from the beginning. |
| **Escape** | Close the demo. |

## One surface, two callers

[Marshall.cs](Marshall.cs) defines the head, torso and limbs as a signed distance field. The pixel shader marches an orthographic ray through the field. [Program.cs](Program.cs) calls the same C# `Marshall.Trace` function for pointer picking with the current pose. Changing the shape changes both the silhouette and the clickable area.

[Puppet.cs](Puppet.cs) uses Aibou's two-bone IK solver for both arms. Each solved elbow controls a quadratic curve between the shoulder and hand. Sweeping a constant radius along the curve keeps the clay continuous as it bends. The legs are cylinders with rounded edges. The shader projects the rig over the character for inspection. The right-hand target is interactive. The rest of the controls visualize the pose.

The shader uses [ClaySurface](../../samples/Materials/Clay/ClaySurface.cs) and [ClayPrints](../../samples/Materials/Clay/ClayPrints.cs) with the soft profile. The ray uses the displaced shape. Fine fingerprint ridges, pores, polish and highlights affect shading.

## Film capture

```powershell
dotnet run -c Release --project demos/Aibou.Marshall -- --capture
dotnet run -c Release --project demos/Aibou.Marshall -- --capture --clean
```

Each pass produces 422 square 1080 × 1080 RGBA frames at 30 fps. The first writes to `artifacts/Reveal/Marshall`. The second omits the rig overlay and writes to `artifacts/Reveal/Marshall-clean`. Capture checks wrist placement, picking, head-only mode and two scripted hits. The grid wipe illustrates the shape and material stages. The GPU program compiles before the first frame.

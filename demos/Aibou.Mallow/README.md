# Mallow

Click the marshmallow to make it jump. Move the pointer to turn it and watch the light catch the fingerprints. Escape closes the window.

From the Aibou root on Windows with Direct3D 12 and the repository SDK installed, run

```powershell
dotnet run -c Release --project demos/Aibou.Mallow
```

## One surface, two callers

[Mallow.cs](Mallow.cs) defines a rounded box with a signed distance function. The pixel shader marches along an orthographic ray until it hits the surface. [Program.cs](Program.cs) calls the same C# `Mallow.Trace` function at the clicked position, with the current pose. Changing the shape changes both the rendered silhouette and the clickable area. There is no separate picking mesh or depth readback.

The shader uses [ClaySurface](../../samples/Materials/Clay/ClaySurface.cs) and [ClayPrints](../../samples/Materials/Clay/ClayPrints.cs) with the soft profile. The ray uses the displaced shape. Fine fingerprint ridges, pores, polish and highlights affect shading.

## Film capture

```powershell
dotnet run -c Release --project demos/Aibou.Mallow -- --capture
```

This generates 197 square RGBA frames at 30 fps under `artifacts/Reveal/Mallow`. It sweeps from a grid to the clay finish, moves in for a close-up and tests two scripted hits and one miss. The grid wipe illustrates the shape and material stages. The actual GPU program compiles before the first frame.

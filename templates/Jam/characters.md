# Drawing to playable character

Adapted from the Anime Pilot modeling workflow (MIT). Use drawings you have
permission to use. Never package the sheet, overlays or unlicensed marks.
Start from the [Pilot sample](https://github.com/CuppaXanax/Aibou/tree/main/samples/Characters);
look up individual operations in the [reference](https://github.com/CuppaXanax/Aibou/blob/main/docs/character-modeling.md).

1. **Calibrate once.** Mark soles, crown, chin and pupils on the front and side.
   Divide height in metres by height in pixels. For each landmark write
   `x = (px - centre) * scale`, `y = (sole - py) * scale`. Y is up, +Z forward,
   +X the actor's left. Measure the actual three-quarter angle; don't assume 45°.
   Record crop bounds and landmarks in `PortraitStudio`, not in the mesh.
2. **Fill tables, not vertices.** Copy one builder project and a studio driver.
   Fill `DressForm` landmarks first. Torso rows are `[y, halfWidth, halfDepth,
   centreZ]` in ascending y; use the side for depth. Place `HeadShape`, the
   `FaceDrawing` curves and `HairStyle` guides against the same origin. Set the
   face palette and skin/cloth shadow tints. Build the rig once.
3. **Choose parts.** Fit `Wardrobe` layers inside out and anchor accessories to
   existing bones. Adjust ease, section tables and guide points before changing
   code. Write a reusable part when the topology, attachment or motion changes
   (e.g. hinged armour instead of a sleeve); keep measurements and colours in
   the character. Include every input file in each studio part's cache key.
4. **Check one view.** In the studio project run
   `dotnet run -- --view face0 --preview --sheet <local-sheet.png>`. Compare
   pupils and chin first. Multiply the signed pixel error by reported mm/px,
   convert to metres, correct one number and repeat. Check `face30`, `face90`
   and `--gpu --view full`, then `details` and `walk` for clipping. Don't fix
   a crop error by widening the skull. If nothing moves, check dependencies
   with `--rebuild`; `--no-build` won't pick up edited C#.
5. **Declare.** Use a separate `Aibou.Sdk` class library with
   `Aibou.Modeling.Anime` and `CopyLocalLockFileAssemblies=true`. No window,
   randomness, disk cache or studio references in the builder:

   ```csharp
   using Aibou.Rendering.Anime;
   public static class Roster
   {
       [CharacterModel("Scout")]
       public static AnimeCharacter Make() => ScoutModel.Build();
   }
   ```

6. **F5.** Reference `Aibou.Rendering.Anime` in the host and add this build-only
   item (adjust the path). Use one builder project per independently edited model.

   ```xml
   <ProjectReference Include="..\Scout.Models\Scout.Models.csproj"
     ReferenceOutputAssembly="false" Private="false" OutputItemType="AibouModelAssembly"
     GlobalPropertiesToRemove="RuntimeIdentifier;SelfContained;PublishAot;PublishTrimmed" />
   ```

   Load `await Aibou.Generated.Characters.Scout.LoadAsync(packages)` from the
   host's packed `IContentProvider`. Register `AnimeSurface` once, create an
   `AnimeActor`, and call `Animate` with the character-space direction **to**
   the camera. Dispose the actor before the host. Don't call the builder in
   game code. If the symbol is missing, check the generator diagnostics and
   build-only item in the project using it.

# AI authoring guide

Help the artist make small, playable changes in this repository. Explain choices
in plain language, keep edits focused, and never invent APIs or Unity workflows.

## Where things live

- `src/<Game>.Game/Game.cs` owns game state, content loading, updates, and drawing.
- `src/<Game>.Game/GameLoop.cs` connects input, fixed-step updates, and rendering.
- `Content/` is the drop-in asset folder. Keep subfolders and use forward slashes
  in runtime asset paths. PNG images, GLB models, PCM16 WAV audio, `.aiboumat`
  materials, and `.aiboulvl.json` levels are supported content inputs.
- `src/<Game>.Windows/`, `src/<Game>.Linux/`, and `src/<Game>.Web/` are separate
  platform entrypoints. Shared gameplay belongs in `<Game>.Game`.
- `test/<Game>.UnitTests/` contains fast gameplay logic tests, and
  `test/<Game>.GameTests/` contains deterministic Aibou gameplay scenarios.

## Aibou patterns

- This is an ordinary .NET game using `Aibou.GameApplication`, not a Unity
  project. Do not add `MonoBehaviour`, scenes, prefabs, `GameObject`, Unity
  packages, or Unity editor instructions.
- Load assets in `Game.LoadContentAsync` with `IContentManager`; update state in
  `Update`; draw through the existing Aibou rendering/UI services.
- Use the existing host extensions: Windows uses D3D12/XAudio2, Linux uses
  Vulkan/SDL3, and Web uses WebGPU/Web Audio. Keep platform-specific setup in
  its entrypoint.
- Before guessing an API, inspect the installed Aibou package XML documentation
  under the NuGet cache (`~/.nuget/packages/aibou.*/*/lib/`) or the package's
  `<PackageReference>` and XML docs. Do not duplicate whole API references here.

## Verify changes

Use test-driven development: add a focused unit test or Given/When/Then
`GameScenario`, implement the gameplay change, then run
`dotnet test <Game>.slnx -c Release` to execute both UnitTests and GameTests.
Run `dotnet build src/<Game>.Windows/<Game>.Windows.csproj -c Debug` after
desktop-host changes. Use `dotnet tool run aibou -- publish --project <project> --rid
<win-x64|linux-x64|browser-wasm>` to create and verify a distributable build.
The Web publish also runs a browser smoke test. Pushes and pull requests run the
GitHub Actions preview; after a push, open the `GitHub Pages` deployment URL in
the workflow summary to play the WebGPU build.

Keep content files in `Content/`, build output in `artifacts/`, and secrets out
of source control. CI deployment credentials belong in GitHub Actions secrets.

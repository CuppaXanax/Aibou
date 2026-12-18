# Make and publish a game

Aibou games are ordinary .NET projects. The template, engine packages, MSBuild
SDK, cooker and `aibou` tool are installed from NuGet; a game does not need an
Aibou checkout, Node.js or PowerShell.

## Install and generate

Install .NET SDK 11.0.101 or a later 11.0 feature band. The repository pins
11.0.101 with `rollForward: latestFeature`: fixes within the selected feature
band are allowed, while a future feature band or major SDK cannot silently
change the project toolchain.

For local engine development, build the packages once. Package restore uses the
local folder feed and `packagefeedproxy.microsoft.io`; generated projects do
not assume nuget.org:

```text
dotnet msbuild tools\Aibou.Packages.proj -t:PackAll
```

This writes packages to `artifacts\packages`. `NuGet.Config` enables the local
feed for projects inside the checkout. The generated `NuGet.Config` has the
same local-folder feed plus the configured package proxy. For a generated game
elsewhere, either copy `artifacts\packages` into its `artifacts` folder or
point its local source at the checkout feed:

```text
dotnet nuget add source C:\path\to\aibou\artifacts\packages --name AibouWorkspace --configfile NuGet.Config
```

To consume released packages instead, no local source is required. Install the
template package and create a game anywhere:

```text
dotnet new install Aibou.Templates
dotnet new aibou-jam -n Moonlight -o C:\Games\Moonlight
cd C:\Games\Moonlight
dotnet tool restore
dotnet restore
dotnet build Windows\Moonlight.csproj -c Debug
dotnet run --project Windows\Moonlight.csproj -c Debug
```

With the local feed, install the `.nupkg` from `artifacts\packages` directly:

```text
dotnet new install C:\path\to\aibou\artifacts\packages\Aibou.Templates.0.1.0.nupkg
```

`dotnet tool restore` installs the manifest-pinned `aibou` tool and cooker.
Edit the generated `NuGet.Config` local source path if the packages remain in
the engine checkout; the proxy source is already configured.

## Edit and run

Start in `Game.cs`. `LoadContentAsync` loads the player material once, `Update`
advances gameplay at a fixed step, and `Draw` renders the stage and score.
`GameLoop.cs` keeps jump presses across frames without a simulation step.
Windows and Web hosts are separate projects, with shared gameplay code and
content at the game root.

Open the generated game folder in VS Code with the C# debugger installed.
F5 builds the Windows project with `dotnet build` and launches it; the task does
not invoke a shell script. For a headless one-frame run:

```text
dotnet run --project Windows\Moonlight.csproj -c Debug -- --headless
```

The Windows project uses the NuGet DXC redistributable selected for the process
architecture. Developers do not install `dxc.exe` or add it to `PATH`.

## Content cooking

Put distributable source assets in `Content`. The SDK includes
`Content\**\*` as content items and invokes the packaged cooker incrementally
during build. Cooked files are copied verbatim from the cooker's
`<output>\package\` directory into the app's output or publish `Content\`
directory. A clean no-op build skips cooking; changing or adding an input
rebuilds the package.

The MSBuild integration calls this cooker contract:

```text
Aibou.Cooker cook --source <dir> --output <dir> --target <windows|linux|web> [--configuration <Debug|Release>]
```

Exit codes are 0 for success, 1 for cook errors and 2 for usage errors. Errors
use `file(line,col): error AIBOU####: msg`. Browser builds pass `--target web`;
the web runtime does not decode Zstandard entries, so the web cook target owns
the appropriate compression policy. Runtime content is the complete directory
at `<output>\package\`, not an individual cooker file.

## Check prerequisites and publish

```text
dotnet tool run aibou -- doctor
dotnet tool run aibou -- publish --project Windows\Moonlight.csproj --rid win-x64
dotnet tool run aibou -- publish --project Windows\Moonlight.csproj --rid win-arm64
dotnet tool run aibou -- publish --project Web\Web.csproj --rid browser-wasm
```

Windows publish is self-contained and Native AOT. The tool builds to a fresh
staging folder, runs the shader-capture smoke pass, verifies `shaders.bin`,
runs a second strict smoke pass without capture, then writes a ZIP. Cook-time
shader variants are replacing runtime capture in a parallel workstream; this
capture step is isolated in `aibou publish` and can become a verification step
without changing MSBuild.

The browser target requires `dotnet workload install wasm-tools`, a current
Edge or Chrome with WebGPU enabled, and an HTTPS or localhost origin. Publish
builds the host, runs browser capture and strict smoke passes over the Chrome
DevTools Protocol using the installed Edge/Chrome executable, and writes the
shader archive and ZIP. It does not use Node.js, npm, Playwright or
`jam-browser.mjs`.

Serve a browser build with correct WebAssembly and package MIME types:

```text
dotnet tool run aibou -- serve artifacts\publish\browser-wasm\wwwroot
```

The server binds to loopback only. Use `--port 8081` to choose another port.

## Deploy explicitly

```text
dotnet tool run aibou -- deploy itch --project Web\Web.csproj --rid browser-wasm --itch studio/moonlight
dotnet tool run aibou -- deploy itch --project Windows\Moonlight.csproj --rid win-x64 --itch studio/moonlight
dotnet tool run aibou -- deploy steam --project Windows\Moonlight.csproj --rid win-x64 --app-id 123456 --depot-id 123457 --steam-user studio_build
```

Install and authenticate butler or SteamCMD separately. itch channels are
`html5`, `windows-x64` and `windows-arm64`. Steam deploy generates a SteamPipe
VDF and stages a build only; it does not set a live branch. Passwords and
credentials are never written to the project, manifest, VDF or command-line
configuration.

## Legacy script

`scripts\jam.ps1` and `scripts\jam-browser.mjs` remain for existing checkout
users during migration. They are legacy and will be removed in a later wave.
New games should use the template, NuGet packages, SDK and `aibou` commands.

# Unphased Core

Unphased Core provides platform-independent .NET 8 calculations and contracts
for the Unphased Nights plugin and Unphased Atlas. Both use the shared Orrery
scene. The native renderer and WPF dock host target Windows (`net8.0-windows`).

## Component boundaries

- `src/UnphasedCore/` — shared calculations and contracts (night calculation,
  display formatting, terrain-shadow policy) and the shared orrery source
  (`Orrery/Scene/` authoritative scene JavaScript + catalogue, `Orrery/Renderer/`
  native ClearScript renderer and WPF dock host).
- `tests/UnphasedCore.Tests/` — the Core test suite, including night-accuracy
  golden-value gates.
- `tests/SharedVerification/` — shared verification fixtures (viewer display
  settings) consumed by downstream repositories through the pinned Core identity.
- `tools/ReferenceHost/` — standalone verification host for shared actions.
- `tools/OrreryPack/` — orrery pack tooling.
- `build/` — shared-map generation (`Build-SharedMaps.ps1`), native orrery
  packaging (`Build-NativeOrrery.ps1`, `Orrery-Package.ps1`).
- `tools/orrery/` — the tracked orrery pack (glyph atlas, Earth texture,
  `models.bin`/`states.bin`), asset documentation and third-party licences.
- `assets/` — atlas and plugin orrery image assets and glyph generation inputs.

## Build and test

Use Windows x64, the .NET SDK selected by [global.json](global.json)
(10.0.4xx), the .NET 8 Desktop Runtime and access to NuGet. Run from
the checkout root. No consumer checkout is needed for this suite.

```powershell
dotnet build UnphasedCore.slnx
dotnet test UnphasedCore.slnx --no-build
```

The native renderer (`src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj`) is
Windows-only (WPF + ClearScript/V8) and is included in the solution for Windows
builds.

## Downstream consumption

Consumer repositories (Unphased Nights plugin) resolve this repository through
the single-identity consumption mechanism pinned in their `UnphasedCore.pin`
(version + exact commit SHA): Development mode uses a direct project reference
to a sibling Core checkout; Release mode packs the pinned Core source into a
local filesystem feed and consumes the package. Distribution is local-feed-only
and requires no package publication. See [Contributing](CONTRIBUTING.md).

## Licence

MPL-2.0 (see `LICENSE.txt`). Third-party attribution: `THIRD-PARTY-NOTICES.txt`
and `tools/orrery/THREE-LICENSE.txt`.

## Verification

Run `dotnet test UnphasedCore.slnx` independently. For the combined Windows Vulkan check, run
`pwsh -File build/Build-NativeOrrery.ps1 -Output artifacts/native` followed by
`python tools/OrreryVerification/check_scene.py --plugin-root ../unphased-nina-plugin --bridge-root artifacts/native --output artifacts/scene-check`.
Use a fresh output directory for each run. DockCheck belongs to the plugin.

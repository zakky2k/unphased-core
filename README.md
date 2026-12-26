# Unphased Core

Platform-independent Unphased calculations, contracts and shared orrery source —
the authoritative computation and scene layer consumed by the Unphased Nights
plugin and, ultimately, the Unphased Atlas application.

This repository was established by the UPN-304.8 three-repository migration
(preparation, 2026-12-26). It holds:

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

From a fresh clone of this repository:

```powershell
dotnet build UnphasedCore.slnx
dotnet test UnphasedCore.slnx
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
(decision-4); external publication is not authorised.

## Licence

MPL-2.0 (see `LICENSE.txt`). Third-party attribution: `THIRD-PARTY-NOTICES.txt`
and `tools/orrery/THREE-LICENSE.txt`.
## Verification

Run `dotnet test UnphasedCore.slnx` independently. For the combined Windows Vulkan check, run
`pwsh -File build/Build-NativeOrrery.ps1 -Output artifacts/native` followed by
`python tools/OrreryD2/check_scene.py --plugin-root ../unphased-nina-plugin --bridge-root artifacts/native --output artifacts/scene-check`.
Use a fresh output directory for each run. DockCheck belongs to the plugin.

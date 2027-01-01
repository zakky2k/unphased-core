# Unphased Core

Unphased Core provides platform-independent .NET 8 calculations and contracts
for the Unphased Nights plugin and Unphased Atlas. Both use the same Orrery
catalogue, playback data, textures and shaders. The C# renderer and WPF dock
host target Windows (`net8.0-windows`).

## Windows runtime checks

Development uses the highest installed stable 10.0.4xx SDK from 10.0.404. Verify `dotnet --version` from the checkout and project directory. Previews and other feature bands do not qualify. Keep the .NET 8 runtime prerequisites.

CI and release builds require exactly **10.0.404** from `releaseSdkVersion` in the root `global.json`. Extract the verified Microsoft SDK archive into a separate empty directory. Include any required .NET 8 runtimes in that installation. In a fresh shell set `DOTNET_ROOT` to that directory, prepend it to `PATH` and check `dotnet --version` and `dotnet --info` before restore. Use the same shell through packaging and close it afterwards. A shared installation with a later patch can select the wrong SDK. For direct release commands pass `-p:UnphasedRelease=true` through restore, build, test, pack and publish. Keep the SDK verification log with the output hashes.

The Windows terrain and dock renderers
check for their local bridge and verify the private wgpu runtime digest on each
device open. A missing or mismatched local runtime follows the ordinary GPU
unavailable path even if another renderer has loaded a matching DLL. Restore
the complete package and reopen the affected view to retry.

## Component boundaries

- `src/UnphasedCore/` — shared calculations and contracts (night calculation,
  display formatting, terrain-shadow policy) and the shared orrery source
  (`Orrery/Scene/` browser JavaScript, catalogue and shared shaders,
  `Orrery/Renderer/` native C# scene, SkiaSharp renderer and WPF dock host).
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
- `assets/` — atlas and plugin orrery image assets, glyph generation inputs and [Apple icon artwork](assets/branding/apple/README.md).

## Shared Atlas inputs

The Windows hosts import `build/AtlasShared.props` from the exact Core checkout.
It compiles the shared cache, WPF rendering and standalone planner sources in
`src/AtlasShared` into each host assembly, retaining internal types and embedded
resource names for capability checks. Host logging, N.I.N.A. astrometry and
dock controls remain in the plugin. These sources do not enter the portable
Core assembly. The cross-platform preview links only `atlas/LunarPhotoTone.cs`.
The portable catalogue and WAC recipes live beside that file.

These MPL-2.0 sources and data originate in the public unphased-nina-plugin
revision `0dc29ecebec5d82a7f290b6a979c6c49c5390b3a`. Preserve the source
notices and catalogue credits. Validate changes by building both Windows hosts
and the portable preview against the same checkout.

## Build and test

Use Windows x64, the .NET SDK selected by [global.json](global.json)
(10.0.4xx), the .NET 8 Desktop Runtime and access to NuGet. Run from
the checkout root. No consumer checkout is needed for this suite.

```powershell
dotnet build UnphasedCore.slnx
dotnet test UnphasedCore.slnx --no-build
```

The native renderer (`src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj`) is
included in the solution for Windows builds. The native dock runs C# for
scene playback and interaction. Its package keeps the full offline state
table, SkiaSharp, Vulkan bridge and WGSL shaders. Browser scripts remain
in the source tree and are excluded from the Windows dock payload.

After editing the body constants in `Scene/scene.js` or the ring profile in
`Scene/saturn-ring-profile.js`, run `python tools/orrery/generate_native_catalogue.py`.
This generates `Renderer/Bodies.cs` and the embedded data-only profile
`Renderer/SaturnRingProfile.rgba`. Check both with
`python tools/orrery/generate_native_catalogue.py --check`.
The [asset credits](tools/orrery/ASSETS.md) cover the shared profile.

### Windows Vulkan terrain and imagery

The portable Core assembly and its local NuGet package include the managed
bindings and embedded WGSL shaders. Native libraries load only when a Windows
x64 session opens. Windows applications import `build/VulkanTerrain.targets`
from the matching Core source checkout. The target builds the native bridge
in `obj/terrain/<configuration>` beneath the application project, then copies
`UnphasedTerrain.dll`, `Unphased.Wgpu.2553D71226C96F97.dll` and `Terrain-NOTICES.txt` to
the application and downstream build and publish outputs.

PowerShell 7 runs `build/Build-VulkanTerrain.ps1 -Output <directory>`.
It shares the native Orrery build's pinned wgpu-py 0.33.0 and Zig 0.14.1
Windows x64 wheels. Python with pip downloads missing wheels without
installing them. The wheel provides the C headers. The Windows runtime
comes from pinned wgpu-native sources with the Vulkan backend and WGSL.
The Windows build routes queue submission and device polling errors to
the existing WebGPU callbacks. Both bridges discard incomplete frames on
device loss, allowing their callers to render on CPU and reopen the device.
The restore step disables the upstream Windows HAL default and checks the
finished DLL digest before staging. The first online build downloads a private
Rust toolchain, libclang and assembler under LocalAppData/Unphased/Native.
Use PowerShell 7 and a current Windows tar.exe with zstd support. Reuse
the verified DLL for both bridges. For offline builds set
`ATLAS_ORRERY_WHEELS` to a directory containing both wheels,
`Vulkan-Headers-1.3.296.zip` and the verified `wgpu_native-release.dll`.

For local offline development, both `Build-VulkanTerrain.ps1` and
`Build-NativeOrrery.ps1` accept an optional `-ZigRoot` pointing to the
unmodified extracted `ziglang` folder containing `zig.exe` and `lib`.
The restore checks the complete tree against the pinned wheel before use.
Keep this directory read-only to builds, outside all outputs. Pass the same
argument to `Test-VulkanBudget.ps1` when testing such a build.

### Local terrain tool discovery

The terrain script defaults to isolated restore. On Windows x64, development
callers can opt into discovery with `-ToolchainMode Auto`. The script checks
`-Store` first, then `UNPHASED_TOOLCHAIN_ROOT`, then
`$HOME/.unphased/toolchains`. Use an absolute root with the four offline
inputs above in `wheels/` and Zig 0.14.1 in `windows-0.14.1/deps/ziglang/`.
Keep the store read-only and use separate processes and output directories
for simultaneous builds. Each run keeps its writable Zig caches under
`<output>.inputs`.

Only a missing default store allows automatic online fallback. Use
`-Offline` to forbid downloads. A missing explicit root, incomplete store
or linked input fails the build. Restore validates the pinned files before
use. Warm builds check their stamp and outputs without revalidating unused
compiler contents. Use `-Rebuild` to exercise the full restore checks.

The Windows terrain target advertises `TerrainToolchainDiscoverySupported`.
Consumers that select `UseSharedTerrainToolchain=true` for local development
request Auto. The native Orrery script still requires explicit `-ZigRoot`
for shared compiler use. Keep the two build outputs separate.

To diagnose a store, run the following in PowerShell 7 from the Core root
with a new output directory outside the store. Set `$output` to that path.

```powershell
./build/Build-VulkanTerrain.ps1 -Output $output -ToolchainMode Auto -Offline -Rebuild
```

For missing files or digest failures, leave the original store intact.
Prepare a separate matching set from verified inputs, then repeat the
check with `-Store` pointing to the replacement. To bypass discovery,
use a fresh output directory with `-ToolchainMode Isolated` and omit
`-Store` and `-ZigRoot`. Restore the previous verified root to roll back.

Do not combine discovery with `-ZigRoot` or `ATLAS_ORRERY_WHEELS`.
Use `-ToolchainMode Isolated` for release checks, CI and public reproduction.
Isolated offline builds use `ATLAS_ORRERY_WHEELS` and extract a private
compiler. Run `tests/Test-TerrainToolchain.ps1 -WorkDirectory <new-directory>`
in a local PowerShell 7 process to exercise discovery and rejection cases.

### Native dependencies

The Orrery uses SkiaSharp.NativeAssets.NanoServer 3.119.1 for CPU
rasterisation. Windows supplies fonts, presentation and the Vulkan driver.
The restore script checks archive hashes before
extraction. The terrain build keeps its inputs beside the output directory
and checks source, tool script, licence and output hashes before reusing a
build. Pass `-Rebuild` for a fresh compilation.

Run `./tests/Test-VulkanBudget.ps1 -Output <directory>` with the same
build output. The fixture compiles the production terrain code with
simulated Vulkan, system memory and buffer responses. It checks adapter
selection, heap limits, reserve boundaries and allocation accounting.
Use `tests/check_vulkan_budget.py` separately to exercise real hardware.

Build the ABI 4 bridge and managed assembly together. The native bridge
uses separate uniform buffers for coarse and refinement passes on a
single compiled shadow pipeline. Both sessions reject older bridges.
The photo session suppresses repeated page requests within a pixel,
retains uploaded imagery in slots and dispatches sampling and blending. The host chooses which slots to evict. Adapter
initialisation is serialised across photo and terrain sessions.

Each terrain session owns immutable grids and serialises dispatch and readback.
Planetary refinement skips blocks using a conservative height index.
Refined planetary rays and high polar lunar rays sample grid crossings.
The terrain memory limit includes the block index.
Planet batches preserve the requested order of up to two resident grids.
The Moon uses a float overview or packed heights with optional polar caps.
If raw packed grids exceed the upload budget, Core stores each complete
8 × 8 block as its minimum and fixed-width integer differences. The shader
reconstructs the exact unsigned samples before interpolation.
When `UsesCompressedHeights` is set, `UploadCompressedRows` accepts
consecutive 512-row bands and a shorter final band. The encoder reuses
the input band, retains block offsets across bands and uploads only the
used part of its bounded output buffer. Cancellation or an incomplete
read before submission leaves the slot unused. The polar
march uses conservative block ceilings to skip heights below the ray.
Through the polar transition the ray tracks crossings on both grids and
requires both ceilings to be clear before skipping a segment. Incomplete
blocks in this mode or compressed data that still exceed the budget trigger
CPU fallback. `ResidentLunarBytes` counts the uploaded representation.
Both session types try a discrete Vulkan adapter first and then an
integrated adapter if the first is unavailable. Set
`UNPHASED_TERRAIN_ADAPTER` to `discrete` or `integrated` to require one
hardware class. An invalid preference disables acceleration.
On Windows x64, ship the terrain bridge together with the matching
wgpu-native DLL. Its private `wgpuAdapterGetVulkanBudgetSource` export
borrows the selected Vulkan physical device, instance and dispatch function
for the lifetime of the retained adapter. Identical PCI IDs can occur in
remote sessions and on machines with multiple GPUs. The bridge checks the
vendor, device and class and queries `VK_EXT_memory_budget` on that exact
handle. It never picks a device by enumeration order or pools heap budgets.
The bridge counts its own resident allocations as a lower bound and also
checks system headroom on integrated devices. Missing or inconsistent
identity, unavailable or ambiguous heap telemetry, more than 512 MiB of
terrain, more than nine million output pixels or allocations exceeding 75%
of the current local budget with a 128 MiB reserve cause the host to fall
back to CPU. Device errors invalidate the session.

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

## Repeatable managed builds

Core and Orrery use Git metadata only when the Core root has its own
`.git` directory or worktree file. Source exports build without a revision
or SourceLink map, including when extracted inside another repository.
Use the exact Git checkout for release builds and source verification.

Use a fresh Git checkout when adopting updated line-ending rules. Existing
working files can retain their old bytes until checked out again. The C#
compiler records source checksums and Core embeds JSON and WGSL verbatim.
The repository pins these managed inputs to LF. Keep the Saturn binary
resources byte-for-byte unchanged. No global Git configuration is needed.

From a clean checkout run `python tests/check_release_checkout.py` with
Git, Python 3 and the selected SDK. It exports the index twice under
different Git line-ending settings, builds in independent temporary paths
and compares the Release DLL, portable PDB and tracked input bytes.
These exports lack Git metadata. Compare them with each other and use
a clean committed checkout for SourceLink and package verification.

## Verification

Run `dotnet test UnphasedCore.slnx` independently. To verify the exported
terrain ABI on Windows x64, set `UNPHASED_TERRAIN_TEST_DIRECTORY` to the
absolute path of a fresh native output and run
`dotnet test tests/UnphasedCore.Tests --filter FullyQualifiedName=UnphasedCore.Tests.VulkanTerrainTests.BuiltBridgeExportsTheExpectedAbi`.

For the combined Windows Vulkan check, run
`pwsh -File build/Build-NativeOrrery.ps1 -Output artifacts/native` followed by
`python tools/OrreryVerification/check_scene.py --plugin-root ../unphased-nina-plugin --bridge-root artifacts/native --output artifacts/scene-check`.
Use a fresh output directory for each run. DockCheck belongs to the plugin.
The script checks generated inputs, exercises two dock lifetimes with the
exact native build manifest and writes `release.log`. It then builds a
disposable C# probe using the same renderer sources, bridge and shaders.
Two additional dock lifetimes check the position fixtures, off-axis and
grazing occultation cases, Jupiter shadows, Vulkan globe readback and
frame changes during time and camera motion. See `dock.log`. The probe
and its regression commands stay outside the release build.

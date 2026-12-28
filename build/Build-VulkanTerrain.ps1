# MPL-2.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [switch]$Rebuild)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$dir = (New-Item -ItemType Directory -Force -Path $Output).FullName
$work = (New-Item -ItemType Directory -Force -Path "$dir.inputs").FullName
$source = "$PSScriptRoot/../src/UnphasedCore/Terrain/terrain.c"
$restore = "$PSScriptRoot/Restore-VulkanInputs.ps1"
$licence = "$PSScriptRoot/vendor/wgpu-native-LICENSE.txt"
$bridge = "$dir/UnphasedTerrain.dll"
$runtime = "$dir/wgpu_native-release.dll"
$notices = "$dir/Terrain-NOTICES.txt"
$stamp = "$work/build.sha256"

# Check the actual contents on every build, including the native outputs.
# A changed checkout or damaged payload requires a new verified build.
$inputs = (Get-FileHash -LiteralPath $source,$restore,$licence,$PSCommandPath).Hash
if (!$Rebuild -and (Test-Path -LiteralPath $stamp) -and (Test-Path -LiteralPath $bridge) -and
    (Test-Path -LiteralPath $runtime) -and (Test-Path -LiteralPath $notices)) {
    $expected = $inputs + (Get-FileHash -LiteralPath $bridge,$runtime,$notices).Hash
    if ((Get-Content -LiteralPath $stamp) -join ',' -ceq ($expected -join ',')) { return }
}

& $restore -WorkDirectory $work
$headers = "$work/deps/wgpu/resources"
$zig = "$work/deps/ziglang/zig.exe"
$library = "$headers/wgpu_native-release.dll"
if ((Get-FileHash -LiteralPath $library).Hash -ne '5E26249C40DCDAC43F5ADCA3195FCF40E4EC6C67472B38510165F411FCC198E7') {
    throw 'Unexpected wgpu-native runtime'
}
$exports = [regex]::Matches((Get-Content -LiteralPath $source -Raw),'\bwgpu[A-Z]\w+(?=\()').Value | Sort-Object -Unique
@('LIBRARY wgpu_native-release.dll','EXPORTS') + $exports | Set-Content -LiteralPath "$work/wgpu.def" -Encoding ascii
& $zig dlltool -m i386:x86-64 -d "$work/wgpu.def" -l "$work/wgpu.lib"
if ($LASTEXITCODE) { throw 'Failed to build wgpu import library' }
& $zig cc -target x86_64-windows-gnu -O2 -s -shared -I $headers $source "$work/wgpu.lib" -ldxgi -ldxguid -o "$work/UnphasedTerrain.dll"
if ($LASTEXITCODE) { throw 'Failed to build Vulkan terrain bridge' }
Copy-Item -LiteralPath "$work/UnphasedTerrain.dll" -Destination $bridge -Force
Copy-Item -LiteralPath $library -Destination $runtime -Force
$text = @(
    'UnphasedTerrain.dll is built from UnphasedCore/Terrain/terrain.c under MPL-2.0.'
    'wgpu-native 29.0.1.1 via wgpu-py 0.33.0'
    Get-Content -LiteralPath $licence -Raw
    Get-Content -LiteralPath "$work/deps/wgpu-0.33.0.dist-info/licenses/LICENSE" -Raw
)
[IO.File]::WriteAllText($notices, (($text -join "`n") -replace "`r`n", "`n") + "`n")
$inputs + (Get-FileHash -LiteralPath $bridge,$runtime,$notices).Hash | Set-Content -LiteralPath $stamp -Encoding ascii

# MPL-2.0
param([Parameter(Mandatory)][string]$Dependencies,[Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$dir = (New-Item -ItemType Directory -Force -Path $Output).FullName
$headers = Join-Path $Dependencies 'wgpu/resources'
$zig = Join-Path $Dependencies 'ziglang/zig.exe'
$source = "$PSScriptRoot/../src/UnphasedCore/Terrain/terrain.c"
$library = "$headers/wgpu_native-release.dll"
if ((Get-FileHash $library).Hash -ne '5E26249C40DCDAC43F5ADCA3195FCF40E4EC6C67472B38510165F411FCC198E7') { throw 'Unexpected wgpu-native runtime' }
$exports = [regex]::Matches((Get-Content $source -Raw),'\bwgpu[A-Z]\w+(?=\()').Value | Sort-Object -Unique
@('LIBRARY wgpu_native-release.dll','EXPORTS') + $exports | Set-Content "$dir/wgpu.def" -Encoding ascii
& $zig dlltool -m i386:x86-64 -d "$dir/wgpu.def" -l "$dir/wgpu.lib"
if ($LASTEXITCODE) { throw 'Failed to build wgpu import library' }
& $zig cc -target x86_64-windows-gnu -O2 -s -shared -I $headers $source "$dir/wgpu.lib" -ldxgi -ldxguid -o "$dir/UnphasedTerrain.dll"
if ($LASTEXITCODE) { throw 'Failed to build Vulkan terrain bridge' }
Copy-Item $library $dir

@(
    'UnphasedTerrain.dll is built from UnphasedCore/Terrain/terrain.c under MPL-2.0.'
    'wgpu-native 29.0.1.1 via wgpu-py 0.33.0'
    Get-Content -LiteralPath "$PSScriptRoot/vendor/wgpu-native-LICENSE.txt" -Raw
    Get-Content -LiteralPath "$Dependencies/wgpu-0.33.0.dist-info/licenses/LICENSE" -Raw
) | Set-Content -LiteralPath "$dir/Terrain-NOTICES.txt" -Encoding utf8

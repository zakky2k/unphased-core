# MPL-2.0
param([string]$WorkDirectory, [string]$ZigRoot)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
$dir=if ($WorkDirectory) { (Resolve-Path -LiteralPath $WorkDirectory).Path } else { "$root/artifacts/native/gpu" }
$zig = if ($ZigRoot) { Join-Path $ZigRoot 'zig.exe' } else { "$dir/deps/ziglang/zig.exe" }
$headers="$dir/deps/wgpu/resources"
$env:ZIG_GLOBAL_CACHE_DIR="$dir/cache"
$env:ZIG_LOCAL_CACHE_DIR="$dir/local"
$source="$PSScriptRoot/bridge.c"
$exports=[regex]::Matches((Get-Content $source -Raw),'\bwgpu[A-Z]\w+(?=\()').Value | Sort-Object -Unique
@('LIBRARY Unphased.Wgpu.2553D71226C96F97.dll','EXPORTS') + $exports | Set-Content "$dir/wgpu.def" -Encoding ascii
& $zig dlltool -m i386:x86-64 -d "$dir/wgpu.def" -l "$dir/wgpu.lib"
if($LASTEXITCODE){throw 'import library'}
& $zig cc -target x86_64-windows-gnu -O2 -s -shared -I $headers $source "$dir/wgpu.lib" -o "$dir/atlas_gpu.dll"
if($LASTEXITCODE){throw 'bridge compile'}

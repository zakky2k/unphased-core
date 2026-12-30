# MPL-2.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output, [string]$ZigRoot)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Orrery-Package.ps1"
$root = Split-Path $PSScriptRoot
$work = (New-Item -ItemType Directory -Force -Path $Output).FullName
& "$PSScriptRoot/Restore-VulkanInputs.ps1" -WorkDirectory $work -ZigRoot $ZigRoot
& "$root/src/UnphasedCore/Orrery/Renderer/Native/Build-Bridge.ps1" -WorkDirectory $work -ZigRoot $ZigRoot
$project = "$root/src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj"
$renderer = Join-Path $work 'renderer'
& dotnet publish $project -c Release --no-self-contained -p:WEBGPU=true "-p:BridgeRoot=$work/" -o $renderer -v:q
if ($LASTEXITCODE) { throw 'Failed to build the private Orrery renderer.' }

# The package list excludes browser scripts and private JavaScript runtimes.
# Reject a restored dependency even when its DLL would be filtered out at staging.
$dependencies = Get-Content -LiteralPath "$renderer/Unphased.Orrery.deps.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($library in $dependencies.libraries.Keys) {
    if ($library -match '^(Microsoft\.ClearScript(?:\.|/)|Newtonsoft\.Json/)') {
        throw "Unexpected native Orrery dependency $library"
    }
}

# Both native packages provide the same filename. Verify the actual publish
# output so NuGet resolution changes cannot silently restore the Win32 binary.
if ((Get-FileHash -LiteralPath "$renderer/libSkiaSharp.dll" -Algorithm SHA256).Hash -ne
    '976CF9987A20CB787E86DD168F35189D87AC2A33AC5F73E6745A133347709947') {
    throw 'Expected SkiaSharp.NativeAssets.NanoServer 3.119.1 for win-x64.'
}

# Resolve notices from the same package root and versions as the restored renderer.
$packages = (& dotnet msbuild $project -getProperty:NuGetPackageRoot -p:WEBGPU=true).Trim()
if ($LASTEXITCODE -or !$packages) { throw 'Unable to locate the restored packages.' }
$licenses = [ordered]@{
    'wgpu-native 29.0.1.1 (6aed50955d934ac36049ba8d002034841633ae02)' = "$PSScriptRoot/vendor/wgpu-native-LICENSE.txt"
    'wgpu-py 0.33.0' = "$work/deps/wgpu-0.33.0.dist-info/licenses/LICENSE"
    'SkiaSharp 3.119.1' = "$packages/skiasharp/3.119.1/LICENSE.txt"
    'SkiaSharp.NativeAssets.NanoServer 3.119.1' = "$packages/skiasharp.nativeassets.nanoserver/3.119.1/LICENSE.txt"
    'SkiaSharp third parties' = "$packages/skiasharp.nativeassets.nanoserver/3.119.1/THIRD-PARTY-NOTICES.txt"
}
$bridgeHeader = @'
Unphased Nights native renderer — component notices
===================================================

atlas_gpu.dll — Unphased native bridge (MPL-2.0)
-----------------------------------------------
atlas_gpu.dll is Unphased Nights code, not third-party: it is built from
src/UnphasedCore/Orrery/Renderer/Native/bridge.c under the project's MPL-2.0
licence (LICENSE.txt) with the Zig 0.14.1 compiler (a build tool; not
redistributed). It links
the wgpu-native runtime redistributed as Unphased.Wgpu.2553D71226C96F97.dll below.

renderer/Unphased.Orrery.dll — Unphased native renderer (MPL-2.0)
-----------------------------------------------------------------
Unphased Nights code (the renderer, scene and bridge sources under
src/UnphasedCore/Orrery), released under the project's MPL-2.0 licence.

Redistributed third-party components (full licence texts follow, resolved
from the same package root and versions as the restored renderer):
wgpu-native 29.0.1.1 (MIT, Vulkan-only build from source), wgpu-py 0.33.0
headers (MIT) and SkiaSharp 3.119.1 (MIT, including NanoServer assets).

'@
$notices = foreach ($name in $licenses.Keys) {
    $name
    Get-Content -LiteralPath $licenses[$name] -Raw
    ''
}
($bridgeHeader + ($notices -join "`n")) | Set-Content -LiteralPath "$renderer/NOTICES.txt" -Encoding utf8
$lines = foreach ($file in $OrreryRendererFiles) {
    $source = (Get-Item -LiteralPath (Join-Path $renderer $file)).FullName
    "$source|renderer/$file"
}
$lines | Set-Content -LiteralPath "$work/files.txt" -Encoding utf8

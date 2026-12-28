# MPL-2.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Orrery-Package.ps1"
$root = Split-Path $PSScriptRoot
$work = (New-Item -ItemType Directory -Force -Path $Output).FullName
& "$PSScriptRoot/Restore-VulkanInputs.ps1" -WorkDirectory $work
& "$root/src/UnphasedCore/Orrery/Renderer/Native/Build-Bridge.ps1" -WorkDirectory $work
$project = "$root/src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj"
$renderer = Join-Path $work 'renderer'
& dotnet publish $project -c Release --no-self-contained -p:WEBGPU=true "-p:BridgeRoot=$work/" -o $renderer -v:q
if ($LASTEXITCODE) { throw 'Failed to build the private Orrery renderer.' }

# Resolve notices from the same package root and versions as the restored renderer.
$packages = (& dotnet msbuild $project -getProperty:NuGetPackageRoot -p:WEBGPU=true).Trim()
if ($LASTEXITCODE -or !$packages) { throw 'Unable to locate the restored packages.' }
$licenses = [ordered]@{
    'wgpu-native 29.0.1.1 (6aed50955d934ac36049ba8d002034841633ae02)' = "$PSScriptRoot/vendor/wgpu-native-LICENSE.txt"
    'wgpu-py 0.33.0' = "$work/deps/wgpu-0.33.0.dist-info/licenses/LICENSE"
    'ClearScript 7.5.1.1' = "$packages/microsoft.clearscript.core/7.5.1.1/License.txt"
    'SkiaSharp 3.119.1' = "$packages/skiasharp/3.119.1/LICENSE.txt"
    'SkiaSharp native' = "$packages/skiasharp.nativeassets.win32/3.119.1/LICENSE.txt"
    'SkiaSharp third parties' = "$packages/skiasharp.nativeassets.win32/3.119.1/THIRD-PARTY-NOTICES.txt"
    'Newtonsoft.Json 13.0.3' = "$packages/newtonsoft.json/13.0.3/LICENSE.md"
}
foreach ($name in 'LICENSE', 'LICENSE.v8', 'LICENSE.strongtalk', 'LICENSE.fdlibm') {
    $licenses["V8 $name"] = "$packages/microsoft.clearscript.v8.native.win-x64/7.5.1.1/licenses/V8/$name"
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
the wgpu-native runtime redistributed as wgpu_native-release.dll below.

renderer/Unphased.Orrery.dll — Unphased native renderer (MPL-2.0)
-----------------------------------------------------------------
Unphased Nights code (the renderer, scene and bridge sources under
src/UnphasedCore/Orrery), released under the project's MPL-2.0 licence.

Redistributed third-party components (full licence texts follow, resolved
from the same package root and versions as the restored renderer):
wgpu-native 29.0.1.1 (MIT, via the wgpu-py 0.33.0 wheel), ClearScript 7.5.1.1
(MIT), V8 (BSD-3-class licences), SkiaSharp 3.119.1 (MIT), Newtonsoft.Json
13.0.3 (MIT).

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

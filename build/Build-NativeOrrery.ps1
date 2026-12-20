# MPL-2.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/Orrery-Package.ps1"
$root = Split-Path $PSScriptRoot
$work = (New-Item -ItemType Directory -Force -Path $Output).FullName
$inputs = if ($env:ATLAS_ORRERY_WHEELS) {
    (Resolve-Path -LiteralPath $env:ATLAS_ORRERY_WHEELS).Path
} else {
    Join-Path $work 'wheels'
}

# Extract build inputs without installing either package into the user's Python.
# Verify the archives before running the compiler, including for offline builds.
$wheels = [ordered]@{
    'wgpu-0.33.0-py3-none-win_amd64.whl' = '8F17BD24115D74657234EACD5410D7CC1E6B6366EF9FF515E99D7463E17E8895'
    'ziglang-0.14.1-py3-none-win_amd64.whl' = 'E4F7E089A44D5CE34181853A90CDB8456E63C6640F5D44B844A117055326C375'
}
foreach ($file in $wheels.Keys) {
    $path = Join-Path $inputs $file
    if (!(Test-Path -LiteralPath $path) -and !$env:ATLAS_ORRERY_WHEELS) {
        $name, $version = $file.Split('-')[0, 1]
        & python -m pip download --only-binary=:all: --platform win_amd64 --no-deps --dest $inputs "$name==$version"
        if ($LASTEXITCODE) { throw "Cannot restore $file" }
    }
    if ((Get-FileHash -LiteralPath $path).Hash -ne $wheels[$file]) { throw "Unexpected native input $file" }
    [IO.Compression.ZipFile]::ExtractToDirectory($path, "$work/deps", $true)
}
& "$root/tools/OrreryD2/Build-Bridge.ps1" -WorkDirectory $work
$project = "$root/tools/OrreryNative/OrreryNative.csproj"
$renderer = Join-Path $work 'renderer'
& dotnet publish $project -c Release --no-self-contained -p:D2=true "-p:BridgeRoot=$work/" -o $renderer -v:q
if ($LASTEXITCODE) { throw 'Failed to build the private Orrery renderer.' }

# Resolve notices from the same package root and versions as the restored renderer.
$packages = (& dotnet msbuild $project -getProperty:NuGetPackageRoot -p:D2=true).Trim()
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
$notices = foreach ($name in $licenses.Keys) {
    $name
    Get-Content -LiteralPath $licenses[$name] -Raw
    ''
}
$notices | Set-Content -LiteralPath "$renderer/NOTICES.txt" -Encoding utf8
$lines = foreach ($file in $OrreryRendererFiles) {
    $source = (Get-Item -LiteralPath (Join-Path $renderer $file)).FullName
    "$source|renderer/$file"
}
$lines | Set-Content -LiteralPath "$work/files.txt" -Encoding utf8

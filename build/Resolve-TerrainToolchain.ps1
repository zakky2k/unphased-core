# SPDX-License-Identifier: MPL-2.0
# Resolve inputs before creating either output directory. Digest checks remain
# in the restore scripts so callers cannot replace the pinned versions.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Output,
    [string]$Store,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Automatic terrain tooling requires Windows x64.'
}
if ($env:CI -or $env:GITHUB_ACTIONS -or ($env:UnphasedCoreMode -and $env:UnphasedCoreMode -ne 'Development')) {
    throw 'Automatic terrain tooling is for local development only. Use isolated mode.'
}
if ($env:ATLAS_ORRERY_WHEELS) {
    throw 'Use isolated mode for ATLAS_ORRERY_WHEELS or unset it before automatic discovery.'
}

function Assert-UnlinkedPath([string]$Path) {
    for ($p = $Path; $p; $p = [IO.Path]::GetDirectoryName($p)) {
        try { $attributes = [IO.File]::GetAttributes($p) }
        catch [IO.FileNotFoundException], [IO.DirectoryNotFoundException] { continue }
        if ($attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked terrain path: $p" }
    }
}

$source = 'explicit'
if (!$Store) { $Store = $env:UNPHASED_TOOLCHAIN_ROOT; $source = 'environment' }
if (!$Store) { $Store = Join-Path $HOME '.unphased/toolchains'; $source = 'default' }
if (![IO.Path]::IsPathFullyQualified($Store)) {
    throw 'Use an absolute path for -Store or UNPHASED_TOOLCHAIN_ROOT.'
}
$Store = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Store))
Assert-UnlinkedPath $Store
$dir = [IO.Path]::TrimEndingDirectorySeparator($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output))
foreach ($path in $dir, "$dir.inputs") {
    Assert-UnlinkedPath $path
    if ("$path\".StartsWith("$Store\", [StringComparison]::OrdinalIgnoreCase) -or
        "$Store\".StartsWith("$path\", [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Keep terrain output and its .inputs directory separate from the toolchain store.'
    }
    if ([IO.Directory]::Exists($path)) {
        # Reject directory links before descending into an existing output tree.
        foreach ($entry in ([IO.DirectoryInfo]::new($path)).EnumerateFileSystemInfos('*', [IO.SearchOption]::AllDirectories)) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Linked terrain output: $entry"
            }
        }
    }
}
if (!(Test-Path -LiteralPath $Store)) {
    if ($source -ne 'default' -or $Offline) { throw "Missing $source toolchain store: $Store" }
    Write-Host 'Terrain: default toolchain absent, using isolated restore.'
    return
}

$wheels = Join-Path $Store 'wheels'
$zig = Join-Path $Store 'windows-0.14.1/deps/ziglang'
foreach ($name in 'ziglang-0.14.1-py3-none-win_amd64.whl', 'wgpu-0.33.0-py3-none-win_amd64.whl',
                  'Vulkan-Headers-1.3.296.zip', 'wgpu_native-release.dll') {
    $file = Join-Path $wheels $name
    Assert-UnlinkedPath $file
    if (![IO.File]::Exists($file)) { throw "Missing pinned terrain input: $file" }
}
Assert-UnlinkedPath "$zig/zig.exe"
if (![IO.File]::Exists("$zig/zig.exe")) { throw "Missing Zig 0.14.1 compiler in $zig" }
Write-Host "Terrain: using $source toolchain store."
[pscustomobject]@{ Zig = $zig; Wheels = $wheels }

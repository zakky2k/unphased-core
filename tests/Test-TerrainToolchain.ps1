# SPDX-License-Identifier: MPL-2.0
# Windows x64, PowerShell 7. Uses only synthetic inputs and never downloads.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows -or $env:CI -or $env:GITHUB_ACTIONS) { throw 'Run this test in a local Windows shell.' }
$root = (New-Item -ItemType Directory -Path $WorkDirectory).FullName
$build = "$PSScriptRoot/../build/Build-VulkanTerrain.ps1"
$resolve = "$PSScriptRoot/../build/Resolve-TerrainToolchain.ps1"
$out = "$root/output"
$store = "$root/store"
$compiler = "$store/windows-0.14.1/deps/ziglang"
$wheels = "$store/wheels"

function Assert-Rejection([scriptblock]$Action, [string]$Expected) {
    try { & $Action }
    catch {
        if ($_.Exception.Message -notlike $Expected) { throw }
        Write-Host "Rejected as expected: $Expected"
        return
    }
    throw "Expected rejection: $Expected"
}

$previous = @{}
foreach ($name in 'UNPHASED_TOOLCHAIN_ROOT','ATLAS_ORRERY_WHEELS','USERPROFILE','CI','UnphasedCoreMode') {
    $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
    $env:UnphasedCoreMode = 'Development'
    $env:ATLAS_ORRERY_WHEELS = $null
    $env:UNPHASED_TOOLCHAIN_ROOT = $null
    # Change HOME only for a fresh test process, without touching the actual default.
    $env:USERPROFILE = $root
    $fallback = & pwsh -NoProfile -File $resolve -Output $out
    if ($LASTEXITCODE -or "$fallback" -notlike '*default toolchain absent*') { throw 'Expected isolated fallback' }
    $offline = & pwsh -NoProfile -File $resolve -Output $out -Offline 2>&1
    if (!$LASTEXITCODE -or "$offline" -notlike '*Missing default toolchain*') { throw 'Offline fallback attempted' }

    $env:UNPHASED_TOOLCHAIN_ROOT = "$root/missing"
    Assert-Rejection { & $resolve -Output $out } 'Missing environment*'
    Assert-Rejection { & $resolve -Output $out -Store relative } 'Use an absolute*'
    Assert-Rejection { & $resolve -Output $out -Store $store } 'Missing explicit*'
    Assert-Rejection { & $build -Output $out -Store $store } 'Specify -ToolchainMode*'
    Assert-Rejection { & $build -Output $out -Offline } 'Isolated offline*'
    Assert-Rejection { & $build -Output $out -ToolchainMode Isolated -ZigRoot $compiler } 'Explicit isolation*'
    Assert-Rejection { & $build -Output $out -ToolchainMode Auto -ZigRoot $compiler } 'Do not combine*'
    $env:CI = 'true'
    Assert-Rejection { & $build -Output $out -ToolchainMode Auto } 'Automatic terrain tooling is for local*'
    $env:CI = $null
    $env:UnphasedCoreMode = 'Release'
    Assert-Rejection { & $build -Output $out -ToolchainMode Auto } 'Automatic terrain tooling is for local*'
    $env:UnphasedCoreMode = 'Development'
    $env:ATLAS_ORRERY_WHEELS = $wheels
    Assert-Rejection { & $resolve -Output $out } 'Use isolated mode*'
    $env:ATLAS_ORRERY_WHEELS = $null

    $null = New-Item -ItemType Directory -Path $compiler,$wheels
    Assert-Rejection { & $resolve -Output "$store/out" -Store $store } 'Keep terrain output*'
    Assert-Rejection { & $resolve -Output $out -Store $store } 'Missing pinned*'
    $null = New-Item -ItemType Junction -Path "$root/alias" -Target $store
    Assert-Rejection { & $resolve -Output $out -Store "$root/alias" } 'Linked terrain path*'
    foreach ($file in 'ziglang-0.14.1-py3-none-win_amd64.whl','wgpu-0.33.0-py3-none-win_amd64.whl',
                      'Vulkan-Headers-1.3.296.zip','wgpu_native-release.dll') {
        Set-Content -LiteralPath "$wheels/$file" -Value 'invalid'
    }
    Assert-Rejection { & $resolve -Output $out -Store $store } 'Missing Zig*'
    Set-Content -LiteralPath "$compiler/zig.exe" -Value 'invalid'
    $selected = & $resolve -Output $out -Store $store
    if ([IO.Path]::GetFullPath($selected.Zig) -ne [IO.Path]::GetFullPath($compiler)) { throw 'Wrong explicit root' }
    $env:UNPHASED_TOOLCHAIN_ROOT = $store
    $selected = & $resolve -Output $out
    if ([IO.Path]::GetFullPath($selected.Wheels) -ne [IO.Path]::GetFullPath($wheels)) { throw 'Wrong environment root' }
    $before = @($env:ZIG_LIB_DIR,$env:ZIG_GLOBAL_CACHE_DIR,$env:ZIG_LOCAL_CACHE_DIR)
    Assert-Rejection { & $build -Output $out -ToolchainMode Auto -Offline } 'Unexpected native input*'
    if ($null -ne $env:ATLAS_ORRERY_WHEELS -or
        ($before -join '|') -cne (@($env:ZIG_LIB_DIR,$env:ZIG_GLOBAL_CACHE_DIR,$env:ZIG_LOCAL_CACHE_DIR) -join '|')) {
        throw 'Compiler settings leaked after rejection'
    }
} finally {
    foreach ($name in $previous.Keys) {
        if ($null -eq $previous[$name]) { Remove-Item -LiteralPath "Env:$name" -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
    }
}

# SPDX-License-Identifier: MPL-2.0
# Run after Build-VulkanTerrain.ps1, with its output directory and intact build inputs.
param([Parameter(Mandatory)][string]$Output, [string]$ZigRoot)
$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path -LiteralPath $Output).Path
$work = "$dir.inputs"
$exe = Join-Path $dir 'vulkan_budget.exe'
$zig = if ($ZigRoot) { Join-Path $ZigRoot 'zig.exe' } else { "$work/deps/ziglang/zig.exe" }
& $zig cc -target x86_64-windows-gnu -O1 -UNDEBUG `
    -I "$work/deps/wgpu/resources" -I "$work/deps/Vulkan-Headers-1.3.296/include" `
    "$PSScriptRoot/vulkan_budget.c" "$work/wgpu.lib" -o $exe
if ($LASTEXITCODE) { throw 'Budget fixture compilation failed' }
& $exe
if ($LASTEXITCODE) { throw 'Budget policy assertion failed' }

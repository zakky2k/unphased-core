# SPDX-License-Identifier: MPL-2.0
# Run in a local PowerShell with ATLAS_ORRERY_WHEELS set to verified offline inputs.
param([Parameter(Mandatory)][string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
if (!$env:ATLAS_ORRERY_WHEELS -or $env:CI -or $env:GITHUB_ACTIONS) {
    throw 'Expected a local offline test shell'
}
$restore = "$PSScriptRoot/../build/Restore-VulkanInputs.ps1"
$root = (New-Item -ItemType Directory -Path $WorkDirectory).FullName
$invalid = (New-Item -ItemType Directory -Path "$root/ziglang").FullName
function Confirm-Rejection([string]$Message) {
    try { & $restore -WorkDirectory "$root/build" -ZigRoot $invalid }
    catch {
        if ($_.Exception.Message -notlike $Message) { throw }
        Write-Host "Rejected as expected: $($_.Exception.Message)"
        return
    }
    throw "Accepted an invalid compiler, expected $Message"
}
Confirm-Rejection 'Missing or changed Zig file*'
# Match the length of the first non-empty wheel file to test content checks.
[IO.File]::WriteAllBytes("$invalid/__init__.py", [byte[]]::new(0))
[IO.File]::WriteAllBytes("$invalid/LICENSE", [byte[]]::new(1080))
Confirm-Rejection 'Changed Zig file LICENSE'
$previous = $env:CI
try {
    $env:CI = 'true'
    Confirm-Rejection 'Shared Zig requires*'
} finally { $env:CI = $previous }

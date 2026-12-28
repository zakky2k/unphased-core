# MPL-2.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$work = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
$inputs = if ($env:ATLAS_ORRERY_WHEELS) {
    (Resolve-Path -LiteralPath $env:ATLAS_ORRERY_WHEELS).Path
} else {
    (New-Item -ItemType Directory -Force -Path (Join-Path $work 'wheels')).FullName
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
& pwsh -NoProfile -File "$PSScriptRoot/Restore-VulkanRuntime.ps1" -WorkDirectory $work
if ($LASTEXITCODE) { throw 'Vulkan runtime verification failed' }

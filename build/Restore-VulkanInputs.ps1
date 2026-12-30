# MPL-2.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$WorkDirectory, [string]$ZigRoot)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$work = (New-Item -ItemType Directory -Force -Path $WorkDirectory).FullName
if ($ZigRoot -and (!$env:ATLAS_ORRERY_WHEELS -or $env:CI -or $env:GITHUB_ACTIONS)) {
    throw 'Shared Zig requires explicit offline inputs in a local developer build.'
}

# Verify the whole compiler including its standard library against the pinned
# archive. Never merge a partial extraction or execute an unverified compiler.
function Test-ZigExtraction([string]$Root, [string]$Wheel) {
    $folder = Get-Item -LiteralPath $Root -Force
    if (!$folder.PSIsContainer -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Expected an ordinary Zig directory'
    }
    $files = [Collections.Generic.Dictionary[string,IO.FileInfo]]::new([StringComparer]::Ordinal)
    foreach ($item in $folder.EnumerateFileSystemInfos('*', [IO.SearchOption]::AllDirectories)) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked Zig input $item" }
        if ($item -is [IO.FileInfo]) {
            $files.Add([IO.Path]::GetRelativePath($folder.FullName, $item.FullName).Replace('\','/'), $item)
        }
    }
    $zip = [IO.Compression.ZipFile]::OpenRead($Wheel)
    try {
        foreach ($entry in $zip.Entries) {
            if (!$entry.Name -or !$entry.FullName.StartsWith('ziglang/')) { continue }
            $name = $entry.FullName.Substring(8)
            $file = $files[$name]
            if (!$file -or $file.Length -ne $entry.Length) { throw "Missing or changed Zig file $name" }
            $stream = $entry.Open()
            try { $expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            $stream = $file.OpenRead()
            try { $actual = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
            finally { $stream.Dispose() }
            if ($actual -ne $expected) { throw "Changed Zig file $name" }
            $null = $files.Remove($name)
        }
        if ($files.Count) { throw 'Unexpected files in the Zig directory' }
    } finally { $zip.Dispose() }
}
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
    if ($ZigRoot -and $file.StartsWith('ziglang-')) {
        Test-ZigExtraction $ZigRoot $path
    } else {
        [IO.Compression.ZipFile]::ExtractToDirectory($path, "$work/deps", $true)
    }
}
& pwsh -NoProfile -File "$PSScriptRoot/Restore-VulkanRuntime.ps1" -WorkDirectory $work
if ($LASTEXITCODE) { throw 'Vulkan runtime verification failed' }

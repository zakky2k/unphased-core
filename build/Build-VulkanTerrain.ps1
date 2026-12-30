# MPL-2.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Output,
    [switch]$Rebuild,
    [string]$ZigRoot,
    [ValidateSet('Isolated','Auto')][string]$ToolchainMode = 'Isolated',
    [ValidateNotNullOrEmpty()][string]$Store,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$resolver = "$PSScriptRoot/Resolve-TerrainToolchain.ps1"
$settings = @{}
if ($ToolchainMode -eq 'Auto') {
    if ($ZigRoot) { throw 'Do not combine -ZigRoot with automatic terrain tooling.' }
    $selected = & $resolver -Output $Output -Store $Store -Offline:$Offline
    if ($selected) {
        $ZigRoot = $selected.Zig
        $settings.ATLAS_ORRERY_WHEELS = $selected.Wheels
    }
    $scratch = [IO.Path]::TrimEndingDirectorySeparator($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)) + '.inputs'
    $settings.ZIG_GLOBAL_CACHE_DIR = "$scratch/cache"
    $settings.ZIG_LOCAL_CACHE_DIR = "$scratch/local"
    # Do not let an inherited library override replace the pinned standard library.
    $settings.ZIG_LIB_DIR = $null
} elseif ($Store) {
    throw 'Specify -ToolchainMode Auto to use -Store.'
} elseif ($Offline -and !$env:ATLAS_ORRERY_WHEELS) {
    throw 'Isolated offline builds require ATLAS_ORRERY_WHEELS.'
}
if ($ZigRoot -and $ToolchainMode -eq 'Isolated' -and $PSBoundParameters.ContainsKey('ToolchainMode')) {
    throw 'Explicit isolation cannot use -ZigRoot.'
}
if ($ZigRoot -and (!$IsWindows -or $env:CI -or $env:GITHUB_ACTIONS -or
    ($env:UnphasedCoreMode -and $env:UnphasedCoreMode -ne 'Development'))) {
    throw 'Shared Zig requires a local Windows development build.'
}

function Invoke-TerrainBuild {
    $dir = (New-Item -ItemType Directory -Force -Path $Output).FullName
    $work = (New-Item -ItemType Directory -Force -Path "$dir.inputs").FullName
    $source = "$PSScriptRoot/../src/UnphasedCore/Terrain/terrain.c"
    $restore = "$PSScriptRoot/Restore-VulkanInputs.ps1"
    $licence = "$PSScriptRoot/vendor/wgpu-native-LICENSE.txt"
    $bridge = "$dir/UnphasedTerrain.dll"
    $runtime = "$dir/Unphased.Wgpu.2553D71226C96F97.dll"
    $notices = "$dir/Terrain-NOTICES.txt"
    $stamp = "$work/build.sha256"

    # Check the actual contents on every build, including the native outputs.
    # A changed checkout or damaged payload requires a new verified build.
    $inputs = (Get-FileHash -LiteralPath $source,$restore,"$PSScriptRoot/Restore-VulkanRuntime.ps1",$licence,$PSCommandPath).Hash
    # Switching to an isolated build must restore its own compiler. A warm
    # developer build can reuse verified outputs without invoking Zig at all.
    if ($ToolchainMode -eq 'Auto') { $inputs += (Get-FileHash -LiteralPath $resolver).Hash }
    if ($ZigRoot -or $env:ATLAS_ORRERY_WHEELS) {
        $identity = "$ToolchainMode|$ZigRoot|$env:ATLAS_ORRERY_WHEELS"
        $inputs += [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($identity)))
    }
    if (!$Rebuild -and (Test-Path -LiteralPath $stamp) -and (Test-Path -LiteralPath $bridge) -and
        (Test-Path -LiteralPath $runtime) -and (Test-Path -LiteralPath $notices)) {
        $expected = $inputs + (Get-FileHash -LiteralPath $bridge,$runtime,$notices).Hash
        if ((Get-Content -LiteralPath $stamp) -join ',' -ceq ($expected -join ',')) { return }
    }

    & $restore -WorkDirectory $work -ZigRoot $ZigRoot
    # Vulkan API declarations for the adapter budget query. No Vulkan loader
    # or SDK binaries are redistributed. Offline restores use the wheel folder.
    $version = '1.3.296'
    $inputsPath = if ($env:ATLAS_ORRERY_WHEELS) { $env:ATLAS_ORRERY_WHEELS } else { "$work/wheels" }
    $archive = Join-Path $inputsPath "Vulkan-Headers-$version.zip"
    if (!(Test-Path -LiteralPath $archive) -and !$env:ATLAS_ORRERY_WHEELS) {
        Invoke-WebRequest "https://codeload.github.com/KhronosGroup/Vulkan-Headers/zip/refs/tags/v$version" -OutFile $archive
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne '45A8C99F867A686B85BBB6FA460DAD41840ECFA1CA111A29F044387F47308DCE') {
        throw 'Unexpected Vulkan headers'
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,"$work/deps",$true)
    $vulkan = "$work/deps/Vulkan-Headers-$version"
    $headers = "$work/deps/wgpu/resources"
    $zig = if ($ZigRoot) { Join-Path $ZigRoot 'zig.exe' } else { "$work/deps/ziglang/zig.exe" }
    $library = "$headers/Unphased.Wgpu.2553D71226C96F97.dll"
    $exports = [regex]::Matches((Get-Content -LiteralPath $source -Raw),'\bwgpu[A-Z]\w+(?=\()').Value | Sort-Object -Unique
    @('LIBRARY Unphased.Wgpu.2553D71226C96F97.dll','EXPORTS') + $exports | Set-Content -LiteralPath "$work/wgpu.def" -Encoding ascii
    & $zig dlltool -m i386:x86-64 -d "$work/wgpu.def" -l "$work/wgpu.lib"
    if ($LASTEXITCODE) { throw 'Failed to build wgpu import library' }
    & $zig cc -target x86_64-windows-gnu -O2 -s -shared -I $headers -I "$vulkan/include" $source "$work/wgpu.lib" -o "$work/UnphasedTerrain.dll"
    if ($LASTEXITCODE) { throw 'Failed to build Vulkan terrain bridge' }
    Copy-Item -LiteralPath "$work/UnphasedTerrain.dll" -Destination $bridge -Force
    Copy-Item -LiteralPath $library -Destination $runtime -Force
    $text = @(
        'UnphasedTerrain.dll is built from UnphasedCore/Terrain/terrain.c under MPL-2.0.'
        "Khronos Vulkan-Headers $version. Copyright 2015-2024 The Khronos Group Inc."
        Get-Content -LiteralPath "$vulkan/LICENSES/Apache-2.0.txt" -Raw
        'wgpu-native 29.0.1.1 (Vulkan and WGSL, built from source). Headers from wgpu-py 0.33.0.'
        Get-Content -LiteralPath $licence -Raw
        Get-Content -LiteralPath "$work/deps/wgpu-0.33.0.dist-info/licenses/LICENSE" -Raw
    )
    [IO.File]::WriteAllText($notices, (($text -join "`n") -replace "`r`n", "`n") + "`n")
    $inputs + (Get-FileHash -LiteralPath $bridge,$runtime,$notices).Hash | Set-Content -LiteralPath $stamp -Encoding ascii
}

function Set-ProcessInput([string]$Name, $Value) {
    # An empty ZIG_LIB_DIR is an explicit path, not an absent override.
    if ($null -eq $Value) {
        if (Test-Path "Env:$Name") { Remove-Item -LiteralPath "Env:$Name" }
    } else {
        [Environment]::SetEnvironmentVariable($Name, $Value)
    }
}

# Scope the compiler and archive settings to this invocation, including errors
# and warm returns. Parallel builds use separate processes and output paths.
$previous = @{}
try {
    foreach ($name in $settings.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name)
        Set-ProcessInput $name $settings[$name]
    }
    Invoke-TerrainBuild
} finally {
    foreach ($name in $previous.Keys) {
        Set-ProcessInput $name $previous[$name]
    }
}

# Verify-UnphasedResourceBundle.ps1 - generated resource bundle provenance and integrity
# (UPN-304.9; ported from the UPN-304.6.2 validated PoC, repository-relative defaults).
# Builds (or verifies) a coherent resource bundle manifest: authoritative catalogue,
# generated models.bin/states.bin and the Core revision that produced them.
# Rejects mismatched bundle/Core identities (mixed-revision bundles) and tampered hashes.
# Bundle manifests live outside the source tree by default (artifacts/), so they are
# never mistaken for authored content.
param(
  [ValidateSet('Build', 'Verify')][string]$Mode = 'Verify',
  [string]$ManifestPath,
  [string]$PinPath,
  [string]$CoreSourceRoot
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (-not $ManifestPath) { $ManifestPath = Join-Path $repo 'artifacts/UnphasedCore-resource-bundle.json' }
if (-not $PinPath) { $PinPath = Join-Path $repo 'UnphasedCore.pin' }
if (-not $CoreSourceRoot) { $CoreSourceRoot = $repo }

$bundleFiles = @(
  'src/UnphasedCore/Orrery/Scene/catalogue.json',
  'tools/orrery/models.bin',
  'tools/orrery/states.bin',
  'tools/orrery/glyphs.png'
)

[xml]$pinXml = Get-Content $PinPath -Raw
$pg = $pinXml.Project.PropertyGroup
$pinVersion = $pg.UnphasedCoreVersion
$pinSha = "$($pg.UnphasedCoreCommit)".Trim().ToLowerInvariant()
if (-not $pinSha) { throw 'UnphasedCore.pin declares no UnphasedCoreCommit; run tools/Get-UnphasedCorePackage.ps1 first.' }

function Reject([string]$reason) { Write-Host "REJECTED: $reason"; exit 1 }

if ($Mode -eq 'Build') {
  $entries = foreach ($rel in $bundleFiles) {
    $p = Join-Path $repo ($rel -replace '/', '\')
    if (-not (Test-Path $p)) { throw "bundle input missing: $rel" }
    [pscustomobject]@{ path = $rel; sha256 = (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant() }
  }
  $manifest = [pscustomobject]@{
    coreVersion  = $pinVersion
    coreCommit   = $pinSha
    generatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    files        = @($entries)
  }
  New-Item -ItemType Directory -Force -Path (Split-Path $ManifestPath -Parent) | Out-Null
  $manifest | ConvertTo-Json -Depth 5 | Set-Content $ManifestPath -Encoding utf8
  Write-Host "Bundle manifest built: $ManifestPath (Core $pinSha / $pinVersion)"
  exit 0
}

if (-not (Test-Path $ManifestPath)) { Reject "no bundle manifest at $ManifestPath" }
$m = Get-Content $ManifestPath -Raw | ConvertFrom-Json
if ($m.coreCommit.ToLowerInvariant() -ne $pinSha) {
  Reject "bundle coreCommit $($m.coreCommit) != declared Core identity $pinSha (mixed-revision bundle)"
}
if ($m.coreVersion -ne $pinVersion) {
  Reject "bundle coreVersion $($m.coreVersion) != declared Core version $pinVersion"
}
$expected = $bundleFiles | Sort-Object
$actual = @($m.files | ForEach-Object { $_.path }) | Sort-Object
if (($expected -join ',') -ne ($actual -join ',')) { Reject "bundle file set mismatch: expected $($expected -join ','); manifest $($actual -join ',')" }
foreach ($f in $m.files) {
  $p = Join-Path $repo ($f.path -replace '/', '\')
  if (-not (Test-Path $p)) { Reject "bundle file missing: $($f.path)" }
  $h = (Get-FileHash $p -Algorithm SHA256).Hash.ToLowerInvariant()
  if ($h -ne $f.sha256) { Reject "bundle integrity failure: $($f.path) hash mismatch (tampered or stale)" }
}
Write-Host "PASS: resource bundle coherent for Core $($m.coreCommit); all file hashes verified."
exit 0
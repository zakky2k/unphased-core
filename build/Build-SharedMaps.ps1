[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$root = Split-Path $PSScriptRoot
$source = Join-Path $root 'tools/orrery'
# Rebuild the common Atlas and Orrery pack in catalogue order.
$catalogue = [System.Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText("$source/catalogue.json"))
$assets = $catalogue['assets']
$shared = [ordered]@{
    Titan=512; Mercury=4096; Venus=4096; Jupiter=4096; Saturn=4096; Moon=4096; Mars=4096
    Earth=2048; Sun=2048; Uranus=2048; Neptune=2048
    Io=1024; Europa=1024; Ganymede=1024; Callisto=1024; Enceladus=1024
    Ariel=1024; Charon=1024; Deimos=1024; Dione=1024; Iapetus=1024; Mimas=1024
    Miranda=1024; Oberon=1024; Phobos=1024; Pluto=1024; Rhea=1024; Tethys=1024
    Titania=1024; Triton=1024; Umbriel=1024
}
$output = [IO.MemoryStream]::new()
try {
    foreach ($name in @($assets.AsObject().GetEnumerator() | ForEach-Object Key)) {
        $pos = [int]$output.Position
        $id = $name.ToLowerInvariant()
        $path = if ($name -in 'Uranus','Neptune') {
            "$root/tools/2k_$id.jpg"
        } elseif ($name -in 'Titan','Io','Europa','Ganymede','Callisto','Enceladus') {
            "$root/assets/atlas/$id.jpg"
        } elseif ($shared.Contains($name)) {
            "$root/assets/plugin-orrery/$id.jpg"
        } elseif ($name -in 'New Horizons','Pioneer','Voyager') {
            "$root/assets/plugin-orrery/$id.glb"
        } else {
            throw "Unknown Orrery asset: $name"
        }
        $bytes = [IO.File]::ReadAllBytes($path)
        if ($shared.Contains($name)) {
            if ($bytes[0] -ne 255 -or $bytes[1] -ne 216) { throw "Expected JPEG for $name" }
        } elseif ([Text.Encoding]::ASCII.GetString($bytes, 0, 4) -ne 'glTF' -or
                  [Text.Encoding]::ASCII.GetString($bytes).Contains('EXT_texture_webp')) {
            throw "Expected a WebP-free GLB for $name"
        }
        $output.Write($bytes, 0, $bytes.Length)
        $assets[$name] = [System.Text.Json.Nodes.JsonNode]::Parse("[$pos,$($output.Position - $pos)]")
    }
    foreach ($name in $shared.Keys) {
        if (!$assets.ContainsKey($name)) { throw "Missing shared map for $name" }
    }
    $catalogue['jpegWidths'] = [System.Text.Json.Nodes.JsonNode]::Parse(($shared | ConvertTo-Json -Compress))
    [IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
    [IO.File]::WriteAllBytes("$OutputDirectory/models.bin", $output.ToArray())
    [IO.File]::WriteAllText("$OutputDirectory/catalogue.json", $catalogue.ToJsonString())
} finally {
    $output.Dispose()
}

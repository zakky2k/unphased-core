# Plugin-only payload. Keep the CPU recovery path and the two shaders with the private renderer.
$OrreryRendererFiles = @(
    'adapter.js', 'Unphased.Orrery.dll', 'Unphased.Orrery.deps.json',
    'atlas_gpu.dll', 'wgpu_native-release.dll', 'globe.wgsl', 'ship.wgsl',
    'ClearScript.Core.dll', 'ClearScript.V8.dll', 'ClearScript.V8.ICUData.dll',
    'ClearScriptV8.win-x64.dll', 'Newtonsoft.Json.dll', 'SkiaSharp.dll', 'libSkiaSharp.dll',
    'NOTICES.txt'
)
$OrreryPackageFiles = @(
    'orrery/ASSETS.md', 'orrery/THREE-LICENSE.txt', 'orrery/catalogue.json', 'orrery/earth-blue-marble.jpg',
    'orrery/glyphs.png', 'orrery/models.bin', 'orrery/saturn-ring-profile.js',
    'orrery/scene.js', 'orrery/states.bin'
) + @($OrreryRendererFiles | ForEach-Object { "renderer/$_" })

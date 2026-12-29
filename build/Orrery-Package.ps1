# Plugin-only payload. Keep the CPU recovery path and the two shaders with the private renderer.
$OrreryRendererFiles = @(
    'Unphased.Orrery.dll', 'Unphased.Orrery.deps.json',
    'atlas_gpu.dll', 'wgpu_native-release.dll', 'globe.wgsl', 'ship.wgsl',
    'SkiaSharp.dll', 'libSkiaSharp.dll', 'NOTICES.txt'
)
$OrreryPackageFiles = @(
    'orrery/ASSETS.md', 'orrery/THREE-LICENSE.txt', 'orrery/catalogue.json', 'orrery/earth-blue-marble.jpg',
    'orrery/glyphs.png', 'orrery/models.bin', 'orrery/states.bin'
) + @($OrreryRendererFiles | ForEach-Object { "renderer/$_" })

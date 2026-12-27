# Orrery assets

## Surface maps and models

All Atlas editions and the N.I.N.A. plugin use the same 31 JPEG surfaces in `models.bin`. Mercury, Venus clouds, Mars, Jupiter, Saturn and the Moon use Solar System Scope textures resized where necessary to 4096 × 2048 and re-encoded at JPEG quality 75. Uranus and Neptune retain the original 2K JPEGs. Twelve maps are shared directly with the individual viewers, including the Titan illustration. Spacecraft use JPEG quality 75 except for the lossless PNG New Horizons foil normal map. Rebuild the shared pack with `pwsh -File build/Build-SharedMaps.ps1 -OutputDirectory tools/orrery`.

- **Sun, Mercury, Venus, Earth, Moon, Mars, Jupiter, Saturn, Uranus and Neptune** use the [Solar System Scope maps](https://play.solarsystemscope.com/textures/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Venus uses its cloud-top map.
- **Saturn’s rings** use a 512-sample radial profile from the same texture collection. The 3D view applies it to the main rings with approximate boundaries from the [NASA ring fact sheet](https://nssdc.gsfc.nasa.gov/planetary/factsheet/satringfact.html) and an illustrative planet shadow.
- **Phobos and Deimos**, the **Galilean moons**, **Mimas, Tethys, Dione, Rhea and Iapetus**, the **five major Uranian moons**, and **Triton** use NASA/JPL/USGS mosaics from the JPL [Mars](https://maps.jpl.nasa.gov/tmaps/mars.html), [Jupiter](https://maps.jpl.nasa.gov/tmaps/jupiter.html), [Saturn](https://maps.jpl.nasa.gov/tmaps/saturn.html), [Uranus](https://maps.jpl.nasa.gov/tmaps/uranus.html) and [Neptune](https://maps.jpl.nasa.gov/tmaps/neptune.html) map pages, resized and re-encoded to 1024-pixel JPEG. The Io map includes colour from Galileo. Surface coverage and correction vary by source.
- **Enceladus** uses the [USGS Cassini ISS 110 m global mosaic](https://astrogeology.usgs.gov/search/map/enceladus_cassini_global_mosaic_110m) (February 2010, NASA/JPL/Space Science Institute). To rebuild the shared 1024 × 512 JPEG, run `python tools/prepare-atlas-defaults.py --enceladus-source <path-to-Enceladus_Cassini_mosaic_global_110m.tif>` with Pillow, NumPy and tifffile installed. The original lighting and central meridian are preserved.
- **Pluto and Charon** use the [Pluto enhanced-colour mosaic](https://www.jpl.nasa.gov/images/pia19956-pluto-in-extended-color/) and [Charon mosaic](https://www.jpl.nasa.gov/images/pia19866-global-map-of-plutos-moon-charon/) from NASA/JHUAPL/SwRI. The maps were resized and re-encoded to 1024-pixel JPEG.
- **Titan, the main-belt asteroids, the other trans-Neptunian objects and the comets** use illustrative surfaces. The three comets share one rocky nucleus material with different shapes and tints. The small-body silhouettes are approximations.
- **Voyager 1 and 2** share the [NASA VTAD Voyager model](https://science.nasa.gov/resource/voyager-3d-model/). **Pioneer 10 and 11** share the [NASA/JPL Eyes on the Solar System Pioneer 10 model](https://science.nasa.gov/3d-resources/pioneer/). **New Horizons** uses the [NASA VTAD model](https://science.nasa.gov/resource/new-horizons-3d-model/). The Orrery retains the meshes and re-encodes their textures at up to 512 pixels. The plugin displays a locator when a model cannot be drawn.
- The **2D glyphs** use the repository's Planner sprite sheet and the local [Apollo 17 Earth photograph](https://commons.wikimedia.org/wiki/File:Photo_by_Apollo_17_Earth_(ARC-1972-AS17-148-22727).jpg).

In the N.I.N.A. plugin, `orrery/scene.js` requests spacecraft images through `renderer/adapter.js`. The adapter uses the native renderer when acceleration is available. The renderer source lives in `src/UnphasedCore/Orrery/Renderer/` in Unphased Core. See the [Three.js MIT licence](THREE-LICENSE.txt).

## Shadow events

The Jupiter and Saturn examples enable Natural satellites and Cast shadows, then restore 1× disk size so the foreground moons have the same scale as their shadows. With Name labels enabled, a gold leader identifies the moon casting each visible shadow in close-up. The labels follow the current time and camera. The lunar eclipse uses the Earth view without these callouts.

## Playback

The accompanying catalogue identifies each source, centre, start and sample interval. The Sun is the origin. Planet and Moon positions use Astronomy Engine through UnphasedCore. Additional bodies use JPL Horizons geometric vectors in J2000 ecliptic coordinates, with UTC sample times and velocities in AU/day. The binary table contains six little-endian float32 values per record, transposed into 24 byte planes and gzip compressed. Orbit guides show the available portion of an orbit. Interpolated positions, body orientation and shadow displays are visual approximations. Spacecraft attitude is illustrative.

# Orrery assets

## Surface maps and models

- **Sun, Mercury, Venus, Earth, Moon, Mars, Jupiter, Saturn, Uranus and Neptune** use the [Solar System Scope maps](https://play.solarsystemscope.com/textures/) under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The 2048 × 1024 maps were re-encoded as WebP. Venus uses its cloud-top map.
- **Saturn’s rings** use a 512-sample radial profile from the same texture collection. The 3D view applies it to the main rings with approximate boundaries from the [NASA ring fact sheet](https://nssdc.gsfc.nasa.gov/planetary/factsheet/satringfact.html) and an illustrative planet shadow.
- **Phobos and Deimos**, the **Galilean moons**, **Mimas, Enceladus, Tethys, Dione, Rhea and Iapetus**, the **five major Uranian moons**, and **Triton** use NASA/JPL/USGS mosaics from the JPL [Mars](https://maps.jpl.nasa.gov/tmaps/mars.html), [Jupiter](https://maps.jpl.nasa.gov/tmaps/jupiter.html), [Saturn](https://maps.jpl.nasa.gov/tmaps/saturn.html), [Uranus](https://maps.jpl.nasa.gov/tmaps/uranus.html) and [Neptune](https://maps.jpl.nasa.gov/tmaps/neptune.html) map pages, resized and re-encoded to 1024-pixel WebP. The Io map includes colour from Galileo. Surface coverage and correction vary by source.
- **Pluto and Charon** use the [Pluto enhanced-colour mosaic](https://www.jpl.nasa.gov/images/pia19956-pluto-in-extended-color/) and [Charon mosaic](https://www.jpl.nasa.gov/images/pia19866-global-map-of-plutos-moon-charon/) from NASA/JHUAPL/SwRI. The maps were resized and re-encoded to 1024-pixel WebP.
- **Titan, the main-belt asteroids, the other trans-Neptunian objects and the comets** use illustrative surfaces. The three comets share one rocky nucleus material with different shapes and tints. The small-body silhouettes are approximations.
- **Voyager 1 and 2** share the [NASA VTAD Voyager model](https://science.nasa.gov/resource/voyager-3d-model/). **Pioneer 10 and 11** share the [NASA/JPL Eyes on the Solar System Pioneer 10 model](https://science.nasa.gov/3d-resources/pioneer/). **New Horizons** uses the [NASA VTAD model](https://science.nasa.gov/resource/new-horizons-3d-model/). The Orrery retains the meshes and re-encodes their textures at up to 512 pixels. It renders a locator when WebGL is unavailable.
- The **2D glyphs** use the repository's Planner sprite sheet and the local [Apollo 17 Earth photograph](https://commons.wikimedia.org/wiki/File:Photo_by_Apollo_17_Earth_(ARC-1972-AS17-148-22727).jpg).

The spacecraft viewer bundle is built from the repository source docs/archive/design-probes/orrery/spacecraft-view.mjs with esbuild 0.28.2 and Three.js 0.187.0 as an IIFE named OrrerySpacecraft. See the [Three.js MIT licence](THREE-LICENSE.txt).

## Playback

The accompanying catalogue identifies each source, centre, start and sample interval. The Sun is the origin. Planet and Moon positions use Astronomy Engine through UnphasedCore. Additional bodies use JPL Horizons geometric vectors in J2000 ecliptic coordinates, with UTC sample times and velocities in AU/day. The binary table contains six little-endian float32 values per record, transposed into 24 byte planes and gzip compressed. Orbit guides show the available portion of an orbit. Interpolated positions, body orientation and shadow displays are visual approximations. Spacecraft attitude is illustrative.

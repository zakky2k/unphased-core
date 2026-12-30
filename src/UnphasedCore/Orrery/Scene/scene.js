// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

async function startScene() {
  const dock = location.hostname === 'orrery.unphased.invalid';
  const bridge = dock ? window.chrome.webview : null;
  let clockSession;
  async function load(file) {
    const response = await fetch(file);
    if (!response.ok) throw Error('Missing ' + file);
    return response;
  }
  const [catalogue, states, assets] = await Promise.all([
    load('catalogue.json').then(response => response.json()),
    load('states.bin').then(response => new Response(response.body.pipeThrough(new DecompressionStream('gzip'))).arrayBuffer()),
    load('models.bin').then(response => response.arrayBuffer())
  ]);
  if (catalogue.version !== 1 || states.byteLength !== catalogue.bytes) throw Error('Incompatible ephemeris data');
  // The six little-endian float32 components are compressed by byte plane.
  const bytes = new Uint8Array(states);
  const frames = new Uint8Array(bytes.length);
  const count = bytes.length / 24;
  for (let plane = 0; plane < 24; plane++) {
    for (let i = 0; i < count; i++) frames[i * 24 + plane] = bytes[plane * count + i];
  }
  const samples = new Float32Array(frames.buffer);
  function asset(name) {
    const [offset, length] = catalogue.assets[name];
    return new Uint8Array(assets, offset, length);
  }
  const byId = id => document.getElementById(id);
  const canvas = byId('scene');
  const ctx = canvas.getContext('2d');
  const commands = new Map();
  function bind(id, event, action) {
    if (dock) commands.set(id, action);
    else byId(id).addEventListener(event, e => action(e.target.value));
  }
  const date = byId('date');
  const clock = byId('clock');
  const scrub = byId('scrub');
  const step = byId('step');
  const speed = byId('speed');
  const play = byId('play');
  let unit = step?.value ?? 'day';
  let rate = Number(speed?.value ?? 10);
  let styleName = byId('body-style')?.value ?? 'sphere';
  let siteLabel = '';
  let message = '';
  function notify(text) {
    message = text;
    if (!dock) byId('message').textContent = text;
  }
  const bodyChoice = byId('body');
  const bodyList = byId('body-list');
  const bodyToggle = byId('body-toggle');
  const day = 86400000;
  const start = Date.UTC(1900, 0, 1);
  const end = Date.UTC(2101, 0, 1) - 60000;
  const epoch = Date.UTC(2000, 0, 1, 12);
  const clamp = (value, min, max) => Math.min(max, Math.max(min, value));
  const tau = 2 * Math.PI;
  const activeLayers = new Set(['planets']);
  const overlays = new Set(['names', 'orbits', 'trails', 'shadows']);
  const layerNames = {
    planets: 'Sun and planets', belt: 'Main-belt asteroids', pluto: 'Trans-Neptunian objects',
    comet: 'Comets', moon: 'Natural satellites', voyager: 'Spacecraft'
  };

  // Approximate periods set guide lengths. Satellite orbit radii set the initial camera distance.
  const bodies = [
    {name: 'Sun', color: '#ffc16e'},
    {name: 'Mercury', color: '#d1bba8', period: 88},
    {name: 'Venus', color: '#f1da96', period: 225},
    {name: 'Earth', color: '#77b8ff', period: 365.25},
    {name: 'Mars', color: '#f48c72', period: 687},
    {name: 'Jupiter', color: '#e7b08b', period: 4333},
    {name: 'Saturn', color: '#e4cd9d', period: 10759},
    {name: 'Uranus', color: '#a2e3eb', period: 30688},
    {name: 'Neptune', color: '#789fff', period: 60182},
    {name: 'Ceres', layer: 'belt', color: '#f0ceaa', period: 1681},
    {name: 'Vesta', layer: 'belt', color: '#dccaba', period: 1326},
    {name: 'Pallas', layer: 'belt', color: '#cfb99f', period: 1685},
    {name: 'Hygiea', layer: 'belt', color: '#baa48d', period: 2030},
    {name: 'Pluto', layer: 'pluto', color: '#e8b7b2', period: 90560},
    {name: 'Eris', layer: 'pluto', color: '#e8dde9', period: 204000},
    {name: 'Haumea', layer: 'pluto', color: '#dfd4e5', period: 104000},
    {name: 'Makemake', layer: 'pluto', color: '#d9ac94', period: 112000},
    {name: 'Quaoar', layer: 'pluto', color: '#d6a8a2', period: 105500},
    {name: 'Sedna', layer: 'pluto', color: '#c9958b', period: 4150000},
    {name: 'Halley’s Comet', layer: 'comet', color: '#89efdc', period: 27500},
    {name: 'Encke', layer: 'comet', color: '#a2ddd4', period: 1205},
    {name: 'Hale–Bopp', layer: 'comet', color: '#b5eee5', period: 925000},
    {name: 'Lunar', layer: 'moon', color: '#d8dde9', orbitRadius: .00257, period: 27.3, parent: 'Earth'},
    {name: 'Phobos', layer: 'moon', color: '#c4ac9f', orbitRadius: .000063, period: .319, parent: 'Mars'},
    {name: 'Deimos', layer: 'moon', color: '#cdb9ac', orbitRadius: .000157, period: 1.26, parent: 'Mars'},
    {name: 'Io', layer: 'moon', color: '#fae096', orbitRadius: .00282, period: 1.77, parent: 'Jupiter'},
    {name: 'Europa', layer: 'moon', color: '#e9d8b8', orbitRadius: .00449, period: 3.55, parent: 'Jupiter'},
    {name: 'Ganymede', layer: 'moon', color: '#c3b4a1', orbitRadius: .00716, period: 7.15, parent: 'Jupiter'},
    {name: 'Callisto', layer: 'moon', color: '#b3aca2', orbitRadius: .01259, period: 16.69, parent: 'Jupiter'},
    {name: 'Mimas', layer: 'moon', color: '#c8c9cb', orbitRadius: .00124, period: .94, parent: 'Saturn'},
    {name: 'Enceladus', layer: 'moon', color: '#cde9f0', orbitRadius: .00159, period: 1.37, parent: 'Saturn'},
    {name: 'Tethys', layer: 'moon', color: '#d5dbe2', orbitRadius: .00197, period: 1.89, parent: 'Saturn'},
    {name: 'Dione', layer: 'moon', color: '#c5cfd7', orbitRadius: .00252, period: 2.74, parent: 'Saturn'},
    {name: 'Rhea', layer: 'moon', color: '#e1e3e3', orbitRadius: .00352, period: 4.52, parent: 'Saturn'},
    {name: 'Titan', layer: 'moon', color: '#efc484', orbitRadius: .00817, period: 15.95, parent: 'Saturn'},
    {name: 'Iapetus', layer: 'moon', color: '#c1ab9f', orbitRadius: .0238, period: 79.32, parent: 'Saturn'},
    {name: 'Miranda', layer: 'moon', color: '#b7c5d0', orbitRadius: .00087, period: 1.41, parent: 'Uranus'},
    {name: 'Ariel', layer: 'moon', color: '#c8d6d9', orbitRadius: .00128, period: 2.52, parent: 'Uranus'},
    {name: 'Umbriel', layer: 'moon', color: '#b4bbc7', orbitRadius: .00178, period: 4.14, parent: 'Uranus'},
    {name: 'Titania', layer: 'moon', color: '#c9cbd0', orbitRadius: .00292, period: 8.71, parent: 'Uranus'},
    {name: 'Oberon', layer: 'moon', color: '#b4c6cf', orbitRadius: .0039, period: 13.46, parent: 'Uranus'},
    {name: 'Triton', layer: 'moon', color: '#d1d9e7', orbitRadius: .00237, period: 5.88, parent: 'Neptune'},
    {name: 'Charon', layer: 'moon', requiredLayer: 'pluto', color: '#c8c0bc', orbitRadius: .000131, period: 6.39, parent: 'Pluto'},
    {name: 'Voyager 1', layer: 'voyager', color: '#f7d67f', track: true},
    {name: 'Voyager 2', layer: 'voyager', color: '#ffee9a', track: true},
    {name: 'Pioneer 10', layer: 'voyager', color: '#ecad6b', track: true},
    {name: 'Pioneer 11', layer: 'voyager', color: '#f0b879', track: true},
    {name: 'New Horizons', layer: 'voyager', color: '#ffcb68', track: true}
  ];
  // OrreryPack uses the astronomical name Moon for both state vectors and imagery.
  const catalogueName = body => body.name === 'Lunar' ? 'Moon' : body.name;
  for (const body of bodies) {
    if (body.name === 'Sun') continue;
    const series = catalogue.series[catalogueName(body)];
    if (!series) throw Error('Missing ephemeris for ' + body.name);
    body.series = series;
    series.first = Date.parse(series.start);
    series.step = series.hours * 3600000;
    series.last = series.end ?? series.first + (series.count - 1) * series.step;
  }
  const bodyByName = new Map(bodies.map(body => [body.name, body]));
  const atlasDestinations = new Map(Object.entries(window.atlasViewers ?? {}));
  const earth = bodyByName.get('Earth');
  const moon = bodyByName.get('Lunar');
  const isLayerVisible = body => activeLayers.has(body.layer ?? 'planets')
    && (!body.requiredLayer || activeLayers.has(body.requiredLayer));
  const isSceneBodyVisible = body => isLayerVisible(body)
    || (body === moon && focus === earth && isLayerVisible(earth));
  // Physical radii are separate from the deliberately enlarged display markers.
  const kmPerAu = 149597870.7;
  const radiiKm = new Map(Object.entries({
    Sun: 696340, Mercury: 2440, Venus: 6052, Earth: 6371, Mars: 3390,
    Jupiter: 69911, Saturn: 58232, Uranus: 25362, Neptune: 24622,
    Ceres: 470, Vesta: 263, Pallas: 256, Hygiea: 217, Pluto: 1188, Eris: 1163,
    Haumea: 780, Makemake: 715, Quaoar: 555, Sedna: 500,
    'Halley’s Comet': 5.5, Encke: 2.4, 'Hale–Bopp': 30,
    Lunar: 1737, Phobos: 11, Deimos: 6, Io: 1822, Europa: 1561, Ganymede: 2634,
    Callisto: 2410, Mimas: 198, Enceladus: 252, Tethys: 531, Dione: 561, Rhea: 764,
    Titan: 2575, Iapetus: 735, Miranda: 236, Ariel: 579, Umbriel: 585, Titania: 789,
    Oberon: 761, Triton: 1353, Charon: 606
  }));
  const radiusAu = body => (radiiKm.get(body.name) ?? .003) / kmPerAu;
  const farDistance = 1120;
  const zoomStep = Math.log(2) / 8;
  const orbitLimit = () => 2.2 * radiusAu(focus ?? bodies[0]);
  const glyphBounds = new Map(Object.entries({
    Sun: [9, 76, 247, 247], Lunar: [269, 84, 229, 228],
    Mercury: [516, 84, 220, 227], Venus: [755, 84, 225, 228], Mars: [1005, 83, 235, 232],
    Jupiter: [11, 380, 242, 244], Saturn: [256, 409, 254, 174],
    Uranus: [511, 382, 231, 235], Neptune: [753, 383, 224, 235]
  }));
  const glyphs = new Image();
  glyphs.src = 'glyphs.png';
  glyphs.addEventListener('load', () => invalidate());
  glyphs.addEventListener('error', () => {
    if (!dock) byId('photo-status').textContent = 'Planner artwork is unavailable in this copy.';
  });
  // NASA / Apollo 17, AS17-148-22727 (The Blue Marble). The canvas crops the original scan.
  const earthGlyph = new Image();
  earthGlyph.addEventListener('load', () => invalidate());
  earthGlyph.src = 'earth-blue-marble.jpg';
  const surfaceMaps = new Map();
  const pendingSurfaces = new Map();
  const visibleSurfaces = new Set();
  const surfaceBudget = 64 * 1024 * 1024; // Two full 4096 x 2048 RGBA maps.
  const illustrativeMaps = new Map();
  const sphereBuffers = new Map();
  const globe = !dock && typeof createAtlasGlobeRenderer === 'function'
    ? createAtlasGlobeRenderer(canvas, invalidate) : createGlobeRenderer();
  const bodyColors = new Map(bodies.map(body => {
    const color = Number.parseInt(body.color.slice(1), 16);
    return [body.name, [color >> 16, (color >> 8) & 255, color & 255]];
  }));
  const saturnPole = [Math.sin(.47) * Math.sin(.2), -Math.sin(.47) * Math.cos(.2), Math.cos(.47)];
  const spacecraftFamilies = new Map([
    ['Voyager 1', 'Voyager'], ['Voyager 2', 'Voyager'],
    ['Pioneer 10', 'Pioneer'], ['Pioneer 11', 'Pioneer'],
    ['New Horizons', 'New Horizons']
  ]);
  const irregularShapes = new Map(Object.entries({
    Phobos: [.23, .08], Deimos: [.18, .07], Vesta: [.18, .05],
    Pallas: [.13, .06], Hygiea: [.08, .04], Haumea: [.34, .02],
    'Halley’s Comet': [.40, .15], Encke: [.22, .09], 'Hale–Bopp': [.17, .11]
  }));
  const cometTints = new Map(Object.entries({
    'Halley’s Comet': [118, 101, 88], Encke: [145, 127, 106], 'Hale–Bopp': [132, 122, 112]
  }));
  const imagery = catalogue.assets;
  const models = new Map();
  const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
  const cross = (a, b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
  const subtract = (a, b) => a.map((value, i) => value - b[i]);
  const normalized = v => {
    const length = Math.hypot(...v);
    return length > 0 ? v.map(component => component / length) : [0, 0, 1];
  };
  // Geometric event samples. Apparent contact times include light travel.
  const shadowExamples = new Map([
    ['Lunar', Date.UTC(2025, 2, 14, 6, 58)],
    ['Jupiter', Date.UTC(2025, 2, 14, 18, 15)],
    ['Saturn', Date.UTC(2025, 7, 3, 8, 30)]
  ]);

  function orbitPoint([radius, , , inclination, node, eccentricity = 0], angle) {
    const x = radius * (Math.cos(angle) - eccentricity);
    const shortAxis = radius * Math.sqrt(1 - eccentricity * eccentricity);
    const y = shortAxis * Math.sin(angle) * Math.cos(inclination);
    const z = shortAxis * Math.sin(angle) * Math.sin(inclination);
    return [x * Math.cos(node) - y * Math.sin(node), x * Math.sin(node) + y * Math.cos(node), z];
  }

  // Cubic Hermite interpolation in AU and AU/day, as in OrreryEphemeris.
  function relativePosition(series, at) {
    if (at < series.first || at > series.last) return null;
    const index = Math.min(series.count - 2, Math.floor((at - series.first) / series.step));
    const first = series.first + index * series.step;
    const duration = Math.min(series.step, series.last - first);
    const t = (at - first) / duration;
    const blend = t * t * (3 - 2 * t);
    const offset = series.offset + 6 * index;
    return [0, 1, 2].map(axis => {
      const i = offset + axis;
      return samples[i] * (1 - blend) + samples[i + 6] * blend
        + duration / day * t * (1 - t) * ((1 - t) * samples[i + 3] - t * samples[i + 9]);
    });
  }

  function position(body, at = instant) {
    if (body.name === 'Sun') return [0, 0, 0];
    const local = relativePosition(body.series, at);
    if (!local || !body.parent) return local;
    const origin = position(bodyByName.get(body.parent), at);
    return origin && local.map((value, i) => value + origin[i]);
  }

  // Fixed points keep the belt stable during camera motion and time scrubbing.
  function makeBelt(inner, outer, height) {
    return Array.from({length: 360}, (_, i) => {
      const angle = i * 2.39996323;
      const radius = inner + ((i * 61) % 359) / 359 * (outer - inner);
      return [radius * Math.cos(angle), radius * Math.sin(angle), height * Math.sin(i * 3.17)];
    });
  }
  const belt = makeBelt(2.1, 3.3, .15);
  const kuiper = makeBelt(30, 50, 4);
  const grid = [1, 5, 10, 30, 50, 100].map(radius =>
    Array.from({length: 145}, (_, i) => orbitPoint([radius, 0, 0, 0, 0], i / 144 * tau)));

  let instant = clamp(Date.now(), start, end);
  let frame = 0;
  let playback = null;
  let ticks = [];
  let yaw = -.25;
  let pitch = .88;
  let distance = 80;
  let view = 'whole';
  let opticalZoom = 24;
  let autoFitWhole = true;
  let selected = null;
  let focus = null;
  let projected = [];
  let pointer = null;
  let markerScale = 1;
  let motionUntil = 0;
  let settleTimer;
  let visibleSpacecraftModel = null;
  let observingSite = {latitude: 0, longitude: 0, elevation: 0};
  let observedHorizon = null;
  let observation;
  let observationKey;
  let horizonLookup;
  let observerRequest;
  function refreshObservation() {
    const target = view === 'observer' && !playback && focus && (!focus.layer || focus === moon) ? focus.name : null;
    const request = target && {Body:target, Utc:Math.round(instant), Latitude:observingSite.latitude,
      Longitude:observingSite.longitude, Elevation:observingSite.elevation};
    const key = JSON.stringify(request);
    if (key === observationKey) return;
    observationKey = key;
    observation = null;
    observerRequest?.abort();
    if (!request) return;
    if (dock) {
      bridge.postMessage({observation:request});
      return;
    }
    observerRequest = new AbortController();
    fetch('/api/orrery', {method:'POST', headers:{'Content-Type':'application/json'},
      body:key, signal:observerRequest.signal})
      .then(response => response.ok ? response.json() : null)
      .then(value => {
        if (key !== observationKey || !value || value.body !== target || value.utc !== request.Utc) return;
        observation = value;
        invalidate();
      }).catch(() => { /* Keep geometric coordinates when the Windows helper is unavailable. */ });
  }
  let observerOpticalLimit = 160;
  let bodyMatches = [];
  let bodyIndex = -1;

  const monthsPerStep = {month: 1, year: 12, '10 years': 120, '100 years': 1200};
  function addSteps(time, amount) {
    if (unit === 'hour') return time + amount * day / 24;
    if (unit === 'day') return time + amount * day;
    const target = new Date(time);
    const originalDay = target.getUTCDate();
    target.setUTCDate(1);
    target.setUTCMonth(target.getUTCMonth() + amount * monthsPerStep[unit]);
    const lastDay = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate();
    target.setUTCDate(Math.min(originalDay, lastDay));
    return target.getTime();
  }

  const iso = time => new Date(time).toISOString();
  const showDate = value => window.AtlasDisplay?.date(value) ?? value;
  const timelineLabel = time => {
    const value = iso(time), hm = value.slice(11, 16);
    return showDate(value.slice(0, 10)) + (unit === 'hour' ? ' ' + (window.AtlasDisplay?.time(hm) ?? hm) : '');
  };

  function recenterScrub() {
    ticks = Array.from({length: 61}, (_, i) => addSteps(instant, i - 30))
      .filter(time => time >= start && time <= end);
    if (ticks[0] !== start && addSteps(instant, -30) < start) ticks.unshift(start);
    if (ticks.at(-1) !== end && addSteps(instant, 30) > end) ticks.push(end);
    if (dock) return;
    scrub.max = ticks.length - 1;
    byId('first').textContent = timelineLabel(ticks[0]);
    byId('last').textContent = timelineLabel(ticks.at(-1));
  }

  function tickIndex() {
    let closest = 0;
    for (let i = 1; i < ticks.length; i++) {
      if (Math.abs(ticks[i] - instant) < Math.abs(ticks[closest] - instant)) closest = i;
    }
    return closest;
  }

  function updateTime() {
    if (dock) return;
    const value = iso(instant);
    clock.dateTime = value;
    clock.textContent = window.AtlasDisplay?.stamp(value) ?? value.slice(0, 19).replace('T', ' ') + ' UTC';
    if (document.activeElement !== date) date.value = value.slice(0, 16);
    const closest = tickIndex();
    scrub.value = closest;
    scrub.setAttribute('aria-valuetext', clock.textContent);
    play.textContent = playback ? 'Pause' : 'Play';
  }

  if (!dock) window.addEventListener('atlas-display-change', () => {
    byId('first').textContent = timelineLabel(ticks[0]);
    byId('last').textContent = timelineLabel(ticks.at(-1));
    updateTime();
    if (focus?.series && !position(focus)) byId('camera-status').textContent = coverageText(focus);
  });
  function coverageText(body) {
    return body.name + ' available ' + showDate(body.series.start) + ' – ' + showDate(iso(body.series.last).slice(0,10)) + ' UTC';
  }

  function invalidate() {
    if (!frame) frame = requestAnimationFrame(paint);
  }

  function markCameraMotion() {
    motionUntil = performance.now() + 120;
    clearTimeout(settleTimer);
    settleTimer = setTimeout(invalidate, 130);
  }

  function pause(at = performance.now(), recenter = true) {
    if (!playback) return;
    advance(at);
    playback = null;
    if (recenter) recenterScrub();
    invalidate();
  }

  function advance(at) {
    const elapsed = Math.max(0, at - playback.at);
    instant = clamp(playback.instant + elapsed / 1000 * playback.rate * day, start, end);
    if (instant === end) {
      playback = null;
      recenterScrub();
      notify('Reached the end of the date range.');
    } else if (instant > ticks.at(-1)) {
      recenterScrub();
    }
  }

  function seek(time, recenter = true) {
    playback = null;
    instant = clamp(time, start, end);
    notify(time === instant ? '' : 'Reached the edge of the date range.');
    if (recenter) recenterScrub();
    invalidate();
  }

  bind('play', 'click', () => {
    if (playback) {
      pause();
      return;
    }
    if (instant === end) {
      notify('Choose an earlier date to play forward.');
      return;
    }
    notify('');
    playback = {at: performance.now(), instant, rate};
    invalidate();
  });

  bind('speed', 'change', value => {
    rate = Number(value);
    if (!playback) return;
    const at = performance.now();
    advance(at);
    if (playback) playback = {at, instant, rate};
    invalidate();
  });

  date?.addEventListener('change', () => {
    const value = Date.parse(date.value + 'Z');
    if (!date.validity.valid || !Number.isFinite(value)) {
      notify('Enter a UTC date from 1900 through 2100.');
      return;
    }
    seek(value);
  });
  bind('now', 'click', async () => {
    if (dock) return seek(Date.now());
    const previous = playback, before = instant;
    try {
      const now = await clockSession.serverNow();
      if (previous === playback && (previous || before === instant)) seek(now);
    } catch (error) { notify(error.message); }
  });
  bind('back', 'click', () => {
    pause();
    seek(addSteps(instant, -1));
  });
  bind('forward', 'click', () => {
    pause();
    seek(addSteps(instant, 1));
  });
  bind('step', 'change', value => {
    unit = value;
    pause();
    recenterScrub();
    if (dock) return invalidate();
    const label = unit === 'hour' ? 'hr' : unit;
    byId('back').textContent = '− ' + label;
    byId('forward').textContent = '+ ' + label;
    invalidate();
  });
  scrub?.addEventListener('pointerdown', () => pause(performance.now(), false));
  bind('scrub', 'input', value => {
    markCameraMotion();
    seek(ticks[Number(value)], false);
  });
  function suspendScene() {
    pause();
    for (const load of pendingSurfaces.values()) load.cancel();
    for (const map of surfaceMaps.values()) globe?.release(map);
    surfaceMaps.clear();
    visibleSurfaces.clear();
    illustrativeMaps.clear();
    sphereBuffers.clear();
  }
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) suspendScene();
    else invalidate();
  });
  window.addEventListener('pagehide', suspendScene);
  window.addEventListener('pageshow', () => invalidate());

  function observerAxes() {
    // Same mean sidereal expression and geodetic ellipsoid as tools/mars_earth.py.
    // The scene uses the mean J2000 ecliptic frame.
    const radians = Math.PI / 180;
    const days = (instant - epoch) / day;
    const t = days / 36525;
    const sidereal = ((280.46061837 + 360.98564736629 * days + .000387933 * t ** 2
      - t ** 3 / 38710000 + observingSite.longitude) % 360) * radians;
    const latitude = observingSite.latitude * radians;
    const obliquity = 23.43928 * radians;
    const toEcliptic = ([x, y, z]) => [x, y * Math.cos(obliquity) + z * Math.sin(obliquity),
      -y * Math.sin(obliquity) + z * Math.cos(obliquity)];
    const siderealCos = Math.cos(sidereal);
    const siderealSin = Math.sin(sidereal);
    const sine = Math.sin(latitude);
    const cosine = Math.cos(latitude);
    const zenith = toEcliptic([cosine * siderealCos, cosine * siderealSin, sine]);
    const north = toEcliptic([-sine * siderealCos, -sine * siderealSin, cosine]);
    const east = toEcliptic([-siderealSin, siderealCos, 0]);
    const pole = toEcliptic([0, 0, 1]);
    const eccentricity2 = 6.69437999014e-3;
    const radius = 6378.137 / Math.sqrt(1 - eccentricity2 * sine * sine);
    const earthCenter = position(earth);
    const station = zenith.map((value, i) => earthCenter[i]
      + ((radius + observingSite.elevation / 1000) * value - radius * eccentricity2 * sine * pole[i]) / kmPerAu);
    return {station, zenith, north, east};
  }

  function cameraProjector(width, height) {
    const focusedPosition = focus ? position(focus) : null;
    const center = focusedPosition ?? [0, 0, 0];
    const fromEarth = view === 'observer' && focusedPosition;
    const observer = fromEarth ? observerAxes() : null;
    const offset = observer ? subtract(observer.station, center) : null;
    const cameraDistance = observer ? Math.hypot(...offset)
      : focus && !focusedPosition ? Math.max(distance, 80) : distance;
    const cosYaw = Math.cos(yaw);
    const sinYaw = Math.sin(yaw);
    const cosPitch = Math.cos(pitch);
    const sinPitch = Math.sin(pitch);
    let towardCamera = observer ? normalized(offset) : [sinYaw * cosPitch, cosYaw * cosPitch, -sinPitch];
    if (observer && observation) {
      const az = observation.azimuth * Math.PI / 180;
      const alt = observation.altitude * Math.PI / 180;
      towardCamera = observer.north.map((value, i) =>
        -(value * Math.cos(az) + observer.east[i] * Math.sin(az)) * Math.cos(alt)
        - observer.zenith[i] * Math.sin(alt));
    }
    let right = [-cosYaw, sinYaw, 0];
    if (observer) {
      const horizontal = cross(observer.zenith, towardCamera);
      right = Math.hypot(...horizontal) > 1e-8 ? normalized(horizontal) : observer.east;
    }
    const up = cross(towardCamera, right);
    const transform = point => [dot(point, right), dot(point, up), dot(point, towardCamera)];
    const focalLength = Math.min(width * .86, height) * (observer ? opticalZoom : 1);
    function project(point) {
      const [x, y, z] = transform(subtract(point, center));
      const depth = cameraDistance - z;
      if (depth < cameraDistance * .01) return null;
      const scale = focalLength / depth;
      return {x: width / 2 + x * scale, y: height / 2 - y * scale, depth, scale, focalLength,
        rangeSquared: x * x + y * y + depth * depth};
    }
    function projectSky(direction) {
      const [x, y, depth] = transform(direction);
      if (depth >= -.015) return null;
      return {x: width / 2 - x * focalLength / depth, y: height / 2 + y * focalLength / depth};
    }
    return {project, projectSky, transform, towardCamera, observer};
  }

  function shadowCasters(target, point, transform, light, sunDistance, positions) {
    const targetRadius = radiiKm.get(target.name);
    if (!targetRadius || !overlays.has('shadows')) return [];
    const casters = [];
    for (const [name, radius] of radiiKm) {
      if (name === 'Sun' || name === target.name || !positions.get(bodyByName.get(name))) continue;
      const delta = transform(subtract(positions.get(bodyByName.get(name)), point))
        .map(component => component * kmPerAu / targetRadius);
      const along = dot(delta, light);
      if (along <= 0) continue;
      const lateral = Math.sqrt(Math.max(0, dot(delta, delta) - along * along));
      const spread = along * radiiKm.get('Sun') / (sunDistance * kmPerAu);
      const scaledRadius = radius / targetRadius;
      if (lateral < scaledRadius + spread + 1) casters.push({name, delta, spread, radius: scaledRadius});
    }
    return casters;
  }

  function trimSurfaces() {
    // Only trim after drawing. Evicting a second visible disc during paint
    // would continually reload the same maps in a multi-body scene.
    for (const [name, load] of pendingSurfaces) {
      if (!visibleSurfaces.has(name)) load.cancel();
    }
    let bytes = 0;
    for (const map of surfaceMaps.values()) bytes += map.data.byteLength;
    for (const [name, map] of surfaceMaps) {
      if (bytes <= surfaceBudget) break;
      if (visibleSurfaces.has(name)) continue;
      globe?.release(map);
      surfaceMaps.delete(name);
      bytes -= map.data.byteLength;
    }
  }

  function surfaceMap(name) {
    if (!imagery[name]) return null;
    visibleSurfaces.add(name);
    const cached = surfaceMaps.get(name);
    if (cached) {
      surfaceMaps.delete(name);
      surfaceMaps.set(name, cached);
      return cached;
    }
    if (pendingSurfaces.has(name)) return null;
    const image = new Image();
    const type = 'image/jpeg';
    const url = URL.createObjectURL(new Blob([asset(name)], {type}));
    function release() {
      image.onload = image.onerror = null;
      pendingSurfaces.delete(name);
      URL.revokeObjectURL(url);
    }
    pendingSurfaces.set(name, {cancel() {
      release();
      image.removeAttribute('src');
    }});
    image.onerror = release;
    image.onload = () => {
      release();
      if (image.naturalWidth !== catalogue.jpegWidths[name] || image.naturalHeight * 2 !== image.naturalWidth)
        throw Error('Incorrect surface dimensions for ' + name);
      const source = document.createElement('canvas');
      source.width = image.naturalWidth;
      source.height = image.naturalHeight;
      try {
        const context = source.getContext('2d', {willReadFrequently: true});
        context.drawImage(image, 0, 0);
        surfaceMaps.set(name, context.getImageData(0, 0, source.width, source.height));
      } finally {
        source.width = source.height = 0;
        image.removeAttribute('src');
      }
      trimSurfaces();
      invalidate();
    };
    image.src = url;
    return null;
  }

  function materialFor(body) {
    if (imagery[catalogueName(body)] || body.track) return null;
    if (body.layer === 'comet') return 'comet';
    if (body.layer === 'belt') return 'rock';
    return 'ice';
  }

  function illustrativeMap(material) {
    if (illustrativeMaps.has(material)) return illustrativeMaps.get(material);
    const width = 512;
    const height = 256;
    const tile = document.createElement('canvas');
    tile.width = width;
    tile.height = height;
    const context = tile.getContext('2d', {willReadFrequently: true});
    const image = context.createImageData(width, height);
    let seed = 42 + ['rock', 'ice', 'comet'].indexOf(material) * 317;
    function random() {
      seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
      return seed / 4294967296;
    }
    const levels = [8, 24, 64].map(columns => ({
      columns, rows: columns / 2 + 1,
      values: Float32Array.from({length: columns * (columns / 2 + 1)}, () => random())
    }));
    for (let y = 0; y < height; y++) {
      for (let x = 0; x < width; x++) {
        let value = 158;
        for (let level = 0; level < levels.length; level++) {
          const {columns, rows, values} = levels[level];
          const u = x / width * columns;
          const v = y / height * (rows - 1);
          const col = Math.floor(u);
          const row = Math.floor(v);
          const fx = u - col;
          const fy = v - row;
          const next = (col + 1) % columns;
          const top = values[row * columns + col] * (1 - fx) + values[row * columns + next] * fx;
          const bottom = values[(row + 1) * columns + col] * (1 - fx) + values[(row + 1) * columns + next] * fx;
          value += ((top * (1 - fy) + bottom * fy) - .5) * [100, 66, 45][level];
        }
        value += (random() - .5) * (material === 'comet' ? 28 : 17);
        const pixel = (y * width + x) * 4;
        image.data[pixel] = image.data[pixel + 1] = image.data[pixel + 2] = value;
        image.data[pixel + 3] = 255;
      }
    }
    context.putImageData(image, 0, 0);
    for (let i = 0; i < 68; i++) {
      const x = random() * width;
      const y = 15 + random() * (height - 30);
      const radius = 2 + random() ** 2 * (material === 'comet' ? 25 : 17);
      for (const shift of [-width, 0, width]) {
        const center = x + shift;
        const crater = context.createRadialGradient(center, y, 0, center, y, radius);
        crater.addColorStop(0, '#241a1766');
        crater.addColorStop(.7, '#211c1750');
        crater.addColorStop(.84, '#e8d8c540');
        crater.addColorStop(1, '#e8d8c500');
        context.fillStyle = crater;
        context.fillRect(center - radius, y - radius, radius * 2, radius * 2);
      }
    }
    const map = context.getImageData(0, 0, width, height);
    illustrativeMaps.set(material, map);
    return map;
  }

  function sphereBuffer(radius) {
    const diameter = radius * 2 * Math.min(window.devicePixelRatio || 1, 2);
    const desired = Math.min(diameter, playback || pointer?.drag || performance.now() < motionUntil ? 128 : 512);
    const size = [32, 64, 128, 256, 512].find(resolution => resolution >= desired);
    if (sphereBuffers.has(size)) return sphereBuffers.get(size);
    const tile = document.createElement('canvas');
    tile.width = tile.height = size;
    const context = tile.getContext('2d');
    const image = context.createImageData(size, size);
    const normals = new Float32Array(size * size * 3);
    for (let i = 0; i < size * size; i++) {
      const x = (2 * (i % size + .5) / size) - 1;
      const y = 1 - (2 * (Math.floor(i / size) + .5) / size);
      const z2 = 1 - x * x - y * y;
      normals[i * 3] = x;
      normals[i * 3 + 1] = y;
      normals[i * 3 + 2] = z2 > 0 ? Math.sqrt(z2) : -1;
    }
    const buffer = {tile, context, image, normals};
    sphereBuffers.set(size, buffer);
    return buffer;
  }

  function surfaceAxes(body, point, earthPoint) {
    if (body === earth) {
      const angle = (280.46061837 + 360.98564736629 * (instant - epoch) / day) * Math.PI / 180;
      const tilt = 23.43928 * Math.PI / 180;
      const north = [0, Math.sin(tilt), Math.cos(tilt)];
      const prime = [Math.cos(angle), Math.sin(angle) * Math.cos(tilt), -Math.sin(angle) * Math.sin(tilt)];
      return {north, prime, east:cross(north, prime)};
    }
    const pole = body.name === 'Saturn' ? saturnPole : [0, 0, 1];
    if (body !== moon) {
      const east = normalized(cross(pole, [1, 0, 0]));
      return {east, north: pole, prime: cross(east, pole)};
    }
    const prime = normalized(subtract(earthPoint, point));
    const east = normalized(cross(pole, prime));
    return {east, north: cross(prime, east), prime};
  }

  // Intersect the caster-to-Sun axis with the lit hemisphere of the same
  // unit sphere used by both renderers. Only the near face is visible.
  function shadowSpots(marker, light, casters) {
    const {body, radius, x, y} = marker;
    if (radius < 40 || !['Jupiter', 'Saturn'].includes(body.name)) return [];
    const spots = [];
    for (const caster of casters) {
      if (bodyByName.get(caster.name)?.parent !== body.name) continue;
      const along = dot(caster.delta, light);
      const offset = caster.delta.map((value, i) => value - along * light[i]);
      const height2 = 1 - dot(offset, offset);
      if (height2 <= 0) continue;
      const height = Math.sqrt(height2);
      if (along <= height || offset[2] + height * light[2] <= 0) continue;
      spots.push({
        text: caster.name + ' shadow', depth: marker.depth,
        x: x + radius * (offset[0] + height * light[0]),
        y: y - radius * (offset[1] + height * light[1]),
        radius: radius * (caster.radius + caster.spread)
      });
    }
    return spots;
  }

  function drawSphere(marker, radius, transform, positions) {
    const {x, y, body, point} = marker;
    const material = materialFor(body);
    const map = material ? illustrativeMap(material) : surfaceMap(catalogueName(body));
    const base = cometTints.get(body.name) ?? bodyColors.get(body.name);
    const phase = material ? [...body.name].reduce((sum, character) => sum + character.charCodeAt(0), 0) % 97 / 97 : 0;
    const shape = irregularShapes.get(body.name);
    const emissive = body.name === 'Sun';
    let light = normalized(transform(point.map(value => -value)));
    const casters = emissive ? [] : shadowCasters(body, point, transform, light, Math.hypot(...point), positions);
    const axes = surfaceAxes(body, point, positions.get(earth));
    let east = transform(axes.east);
    let north = transform(axes.north);
    let prime = transform(axes.prime);
    if (body === moon && observation?.lunar) {
      const {observer, up, sun} = observation.lunar;
      const right = cross(up, observer);
      [prime, east, north] = [0,1,2].map(i => [right[i], up[i], observer[i]]);
      light = [dot(right,sun), dot(up,sun), dot(observer,sun)];
    }
    if (casters.length && overlays.has('names')) marker.spots = shadowSpots(marker, light, casters);
    if (globe && map && !shape && !material && radius >= 8 && casters.length <= 4) {
      const size = Math.min(768, Math.ceil(radius * 2 * Math.min(devicePixelRatio, 2)));
      const surface = globe(map, size, east, north, prime, light, emissive, casters);
      if (surface) {
        ctx.drawImage(surface, x - radius, y - radius, radius * 2, radius * 2);
        return;
      }
    }
    const {tile, context, image, normals} = sphereBuffer(radius);
    const pixels = image.data;
    for (let i = 0, pixel = 0; i < normals.length; i += 3, pixel += 4) {
      let nx = normals[i];
      let ny = normals[i + 1];
      let nz = normals[i + 2];
      pixels[pixel + 3] = 0;
      if (nz < 0) continue;
      if (shape) {
        const angle = Math.atan2(ny, nx) - yaw * .5 + phase * tau;
        const edge = 1 - shape[0] * Math.sin(angle) ** 2
          - shape[1] * (.5 + .5 * Math.sin(3 * angle + pitch));
        nx /= edge;
        ny /= edge;
        const z2 = 1 - nx * nx - ny * ny;
        if (z2 < 0) continue;
        nz = Math.sqrt(z2);
      }
      pixels[pixel + 3] = 255;
      let sunlight = Math.max(0, nx * light[0] + ny * light[1] + nz * light[2]);
      for (const caster of casters) {
        const dx = caster.delta[0] - nx;
        const dy = caster.delta[1] - ny;
        const dz = caster.delta[2] - nz;
        const along = dx * light[0] + dy * light[1] + dz * light[2];
        if (along <= 0) continue;
        const lateral = Math.sqrt(Math.max(0, dx * dx + dy * dy + dz * dz - along * along));
        sunlight *= clamp((lateral - caster.radius + caster.spread) / (2 * caster.spread), 0, 1);
      }
      const brightness = emissive ? 1 : .19 + .81 * sunlight;
      if (!map) {
        for (let channel = 0; channel < 3; channel++) pixels[pixel + channel] = base[channel] * brightness;
        continue;
      }
      const longitude = Math.atan2(nx * east[0] + ny * east[1] + nz * east[2],
        nx * prime[0] + ny * prime[1] + nz * prime[2]);
      const latitude = Math.asin(clamp(nx * north[0] + ny * north[1] + nz * north[2], -1, 1));
      const u = ((.5 + longitude / tau + phase) % 1) * map.width;
      const v = (.5 - latitude / Math.PI) * (map.height - 1);
      const col = Math.floor(u);
      const row = Math.floor(v);
      const nextCol = (col + 1) % map.width;
      const nextRow = Math.min(row + 1, map.height - 1);
      const left = col % map.width;
      const du = u - col;
      const dv = v - row;
      for (let channel = 0; channel < 3; channel++) {
        const top = map.data[(row * map.width + left) * 4 + channel] * (1 - du)
          + map.data[(row * map.width + nextCol) * 4 + channel] * du;
        const bottom = map.data[(nextRow * map.width + left) * 4 + channel] * (1 - du)
          + map.data[(nextRow * map.width + nextCol) * 4 + channel] * du;
        const value = top * (1 - dv) + bottom * dv;
        pixels[pixel + channel] = (material ? base[channel] * value / 165 : value) * brightness;
      }
    }
    context.putImageData(image, 0, 0);
    ctx.drawImage(tile, x - radius, y - radius, radius * 2, radius * 2);
  }

  function drawSpacecraft({x, y, body, point}, radius, towardCamera) {
    if (radius < 11 || typeof OrrerySpacecraft === 'undefined') return false;
    const family = spacecraftFamilies.get(body.name);
    if (!models.has(family)) {
      const data = asset(family);
      const chunks = [];
      for (let i = 0; i < data.length; i += 8192) chunks.push(String.fromCharCode(...data.subarray(i, i + 8192)));
      models.set(family, btoa(chunks.join('')));
    }
    const model = models.get(family);
    if (!model) return false;
    const moving = playback || pointer?.drag || performance.now() < motionUntil;
    const size = clamp(Math.ceil(radius * 2 * Math.min(window.devicePixelRatio || 1, 2)), 32, moving ? 192 : 512);
    const texture = OrrerySpacecraft.draw(family, model, size, towardCamera,
      normalized(point.map(value => -value)), invalidate);
    if (!texture) return false;
    ctx.drawImage(texture, x - radius, y - radius, radius * 2, radius * 2);
    if (focus === body) visibleSpacecraftModel = family;
    return true;
  }

  function drawGlyph({x, y, body}, radius) {
    if (body === earth && earthGlyph.naturalWidth) {
      ctx.save();
      ctx.beginPath();
      ctx.arc(x, y, radius, 0, tau);
      ctx.clip();
      ctx.drawImage(earthGlyph, 28, 138, 355, 362, x - radius, y - radius, radius * 2, radius * 2);
      ctx.restore();
      return;
    }
    const bounds = glyphBounds.get(body.name);
    if (bounds && glyphs.naturalWidth) {
      const [, , width, height] = bounds;
      const scale = 2 * radius / (body.name === 'Saturn' ? height : Math.max(width, height));
      const w = width * scale;
      const h = height * scale;
      ctx.drawImage(glyphs, ...bounds, x - w / 2, y - h / 2, w, h);
      return;
    }
    if (body.name === 'Saturn') {
      ctx.beginPath();
      ctx.ellipse(x, y, radius * 1.8, radius * .55, -.25, 0, tau);
      ctx.lineWidth = Math.max(1, radius * .12);
      ctx.strokeStyle = '#d9c6a2';
      ctx.stroke();
    }
    ctx.beginPath();
    ctx.arc(x, y, radius, 0, tau);
    ctx.fillStyle = body.color;
    ctx.fill();
  }

  const saturnRadius = radiiKm.get('Saturn');
  const ringInner = 66900 / saturnRadius;
  const ringOuter = 140270 / saturnRadius;
  const ringAxes = [0, Math.PI / 2].map(angle => orbitPoint([1, 0, 0, .47, .2], angle));
  let ringTile;

  function saturnRingTexture() {
    if (ringTile) return ringTile;
    ringTile = document.createElement('canvas');
    const size = ringTile.width = ringTile.height = 1024;
    const context = ringTile.getContext('2d');
    const image = context.createImageData(size, size);
    const profile = typeof orrerySaturnRingProfile === 'undefined' ? null : atob(orrerySaturnRingProfile);
    const samples = profile ? profile.length / 4 : 0;
    for (let y = 0; y < size; y++) {
      for (let x = 0; x < size; x++) {
        const distance = Math.hypot((x + .5) / size * 2 - 1, (y + .5) / size * 2 - 1) * ringOuter;
        if (distance < ringInner || distance >= ringOuter) continue;
        const pixel = (y * size + x) * 4;
        const fraction = (distance - ringInner) / (ringOuter - ringInner);
        const sample = Math.floor(fraction * samples) * 4;
        const km = distance * saturnRadius;
        const division = km >= 117500 && km <= 122050;
        const encke = km >= 133400 && km <= 133750;
        const opacity = division || encke ? .11 : 1;
        const color = [192, 174, 147, distance < 1.58 ? 75 : 200];
        for (let channel = 0; channel < 4; channel++) {
          const value = profile ? profile.charCodeAt(sample + channel) : color[channel];
          image.data[pixel + channel] = value * (channel === 3 ? opacity : 1.28);
        }
      }
    }
    context.putImageData(image, 0, 0);
    return ringTile;
  }

  function drawSaturnRings({x, y, radius, point}, transform, front) {
    const [a, b] = ringAxes.map(transform);
    const depth = Math.hypot(a[2], b[2]);
    if (depth < 1e-8 && front) return;
    const sun = normalized(point.map(value => -value));
    const sunlight = dot(sun, saturnPole);
    const sameSide = sunlight * (a[0] * b[1] - a[1] * b[0]) >= 0;
    const brightness = (sameSide ? .96 : .67) + .23 * Math.sqrt(Math.abs(sunlight));
    const tile = saturnRingTexture();
    ctx.save();
    ctx.transform(radius * a[0], -radius * a[1], radius * b[0], -radius * b[1], x, y);
    if (depth >= 1e-8) {
      const direction = front ? 1 : -1;
      const nx = direction * a[2] / depth * ringOuter;
      const ny = direction * b[2] / depth * ringOuter;
      ctx.beginPath();
      ctx.moveTo(-ny, nx);
      ctx.lineTo(ny, -nx);
      ctx.lineTo(ny + nx, -nx + ny);
      ctx.lineTo(-ny + nx, nx + ny);
      ctx.closePath();
      ctx.clip();
    }
    const illumination = new Path2D();
    illumination.rect(-ringOuter, -ringOuter, ringOuter * 2, ringOuter * 2);
    if (overlays.has('shadows') && Math.abs(sunlight) < .99) {
      const shadow = new Path2D();
      const direction = Math.atan2(dot(sun, ringAxes[1]), dot(sun, ringAxes[0]));
      // Intersection of the cylindrical planet shadow with the ring plane.
      shadow.ellipse(0, 0, 1 / Math.max(.02, Math.abs(sunlight)), 1, direction, Math.PI / 2, 3 * Math.PI / 2);
      shadow.closePath();
      ctx.save();
      ctx.clip(shadow);
      ctx.filter = 'brightness(0.23)';
      ctx.drawImage(tile, -ringOuter, -ringOuter, ringOuter * 2, ringOuter * 2);
      ctx.restore();
      illumination.addPath(shadow);
    }
    ctx.clip(illumination, 'evenodd');
    ctx.filter = 'brightness(' + brightness + ')';
    ctx.drawImage(tile, -ringOuter, -ringOuter, ringOuter * 2, ringOuter * 2);
    ctx.restore();
  }

  function drawPoints(points, project, color) {
    ctx.fillStyle = color;
    for (const point of points) {
      const p = project(point);
      if (p) ctx.fillRect(p.x, p.y, 1.5, 1.5);
    }
  }

  function drawPath(points, project, color, lineWidth = 1, dash = []) {
    ctx.beginPath();
    let previous = false;
    for (const point of points) {
      const p = project(point);
      if (p) {
        if (previous) ctx.lineTo(p.x, p.y);
        else ctx.moveTo(p.x, p.y);
      }
      previous = Boolean(p);
    }
    ctx.strokeStyle = color;
    ctx.lineWidth = lineWidth;
    ctx.setLineDash(dash);
    ctx.stroke();
    ctx.setLineDash([]);
  }

  function horizonAltitude(azimuth) {
    const points = observingSite.horizon;
    if (!points || points.length < 2) return 0;
    if (Number.isInteger(azimuth) && horizonLookup) return horizonLookup[azimuth];
    const index = points.findIndex(point => point[0] > azimuth);
    const [left, low] = index <= 0 ? points.at(-1) : points[index - 1];
    const [right, high] = index < 0 ? points[0] : points[index];
    const span = (right - left + 360) % 360;
    return low + (high - low) * ((azimuth - left + 360) % 360) / span;
  }

  function drawObserverHorizon(observer, projectSky, towardCamera) {
    const direction = towardCamera.map(value => -value);
    const altitude = Math.asin(clamp(dot(direction, observer.zenith), -1, 1)) * 180 / Math.PI;
    const azimuth = (Math.atan2(dot(direction, observer.east), dot(direction, observer.north)) * 180 / Math.PI + 360) % 360;
    observedHorizon = {altitude, azimuth};
    const horizon = Array.from({length: 361}, (_, i) => {
      const az = i / 360 * tau;
      const alt = horizonAltitude(i % 360) * Math.PI / 180;
      return observer.north.map((value, axis) =>
        (value * Math.cos(az) + observer.east[axis] * Math.sin(az)) * Math.cos(alt)
        + observer.zenith[axis] * Math.sin(alt));
    });
    drawPath(horizon, projectSky, '#91b5bd', 1, [5, 4]);
    ctx.fillStyle = '#c9e6e8';
    ctx.font = '12px system-ui, sans-serif';
    for (const [label, i] of [['N', 0], ['E', 90], ['S', 180], ['W', 270]]) {
      const point = projectSky(horizon[i]);
      if (point) ctx.fillText(label, point.x + 5, point.y - 5);
    }
  }

  function displayRadius(body, projection) {
    const radius = radiusAu(body);
    // The circular marker subtends asin(radius / range). Use the tangent
    // of that angle at the focal plane, not the axial depth of an off-axis body.
    const range2 = projection.rangeSquared;
    const tangentLength = Math.sqrt(Math.max(.01 * range2, range2 - radius * radius));
    return radius * projection.focalLength / tangentLength * markerScale;
  }

  function drawLocator({x, y, body}) {
    ctx.fillStyle = body.color;
    ctx.fillRect(x - 1, y - 1, 2, 2);
  }

  function labelShadows(placed, width, height) {
    const spots = projected.flatMap(marker => marker.spots ?? []);
    for (const spot of spots) {
      const {x, y, text, radius} = spot;
      if (x < 0 || y < 0 || x >= width || y >= height) continue;
      if (projected.some(m => m.depth < spot.depth && Math.hypot(m.x-x, m.y-y) < m.radius)) continue;
      const size = ctx.measureText(text).width;
      const gap = Math.max(12, radius + 6);
      for (const dy of [-1, 1, -2, 2]) {
        const cy = y + dy * (gap + 6);
        if (cy < 11 || cy > height - 11) continue;
        const left = clamp(x + (x < width/2 ? gap : -gap-size), 5, width-size-5);
        const right = left + size;
        if (placed.some(p => Math.abs(p.y - cy) < 17 && p.left < right+5 && p.right > left-5)) continue;
        if (spots.some(s => Math.abs(s.y-cy) < s.radius+9 && s.x > left-s.radius && s.x < right+s.radius)) continue;
        const end = clamp(x,left,right);
        const distance = Math.hypot(end-x,cy-y);
        const start = (radius + 1) / distance;
        ctx.beginPath();
        ctx.moveTo(x + start*(end-x), y + start*(cy-y));
        ctx.lineTo(end, cy);
        ctx.strokeStyle = '#0b1321';
        ctx.lineWidth = 3;
        ctx.stroke();
        ctx.strokeText(text,left,cy);
        ctx.strokeStyle = ctx.fillStyle = '#ffe199';
        ctx.lineWidth = 1;
        ctx.stroke();
        ctx.fillText(text,left,cy);
        placed.push({left,right,y:cy});
        break;
      }
    }
  }

  function paintScene() {
    const {width, height} = canvas.getBoundingClientRect();
    const ratio = Math.min(window.devicePixelRatio || 1, 2);
    const pixelWidth = Math.round(width * ratio);
    const pixelHeight = Math.round(height * ratio);
    if (canvas.width !== pixelWidth || canvas.height !== pixelHeight) {
      canvas.width = pixelWidth;
      canvas.height = pixelHeight;
    }
    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
    ctx.clearRect(0, 0, width, height);
    const {project, projectSky, transform, towardCamera, observer} = cameraProjector(width, height);
    observedHorizon = null;
    const visibleBodies = bodies.filter(body => isSceneBodyVisible(body) && (!observer || body !== earth));
    const positions = new Map(bodies.map(body => [body, position(body)]));

    if (!observer && overlays.has('asteroids')) drawPoints(belt, project, '#b7a28380');
    if (!observer && overlays.has('kuiper')) drawPoints(kuiper, project, '#8eacd680');
    if (!observer && overlays.has('grid')) {
      for (const ring of grid) drawPath(ring, project, '#365367', 1, [2, 4]);
      drawPath([[-100, 0, 0], [0, 0, 0], [100, 0, 0]], project, '#4b687b');
      drawPath([[0, -100, 0], [0, 0, 0], [0, 100, 0]], project, '#4b687b');
    }
    for (const body of observer ? [] : visibleBodies) {
      let guide;
      if (body.track) {
        if (!overlays.has('trails') || !positions.get(body)) continue;
        const first = body.series.first;
        guide = Array.from({length: 161}, (_, i) => position(body, first + (instant - first) * (i / 160)));
      } else {
        if (!overlays.has('orbits') || !body.period) continue;
        if (!positions.get(body)) continue;
        const series = body.series;
        const period = body.period * day;
        const span = Math.min(period, series.last - series.first);
        const first = clamp(instant - span / 2, series.first, series.last - span);
        if (!body.path || Math.abs(body.path.first - first) > span / 100) {
          const points = Array.from({length:145}, (_, i) =>
            relativePosition(series, Math.min(series.last, first + span * (i / 144))));
          body.path = {first, points};
        }
        guide = body.path.points;
        if (body.parent) {
        const origin = positions.get(bodyByName.get(body.parent));
          guide = guide.map(point => point.map((coordinate, axis) => coordinate + origin[axis]));
        }
      }
      if (!guide) continue;
      drawPath(guide, project, body === selected ? '#80aecc' : body.layer ? body.color + '75' : '#354763',
        body === selected ? 1.4 : 1, body.layer === 'comet' || body.track ? [4, 4] : []);
    }
    if (observer) drawObserverHorizon(observer, projectSky, towardCamera);

    projected = [];
    for (const body of visibleBodies) {
      const point = positions.get(body);
      const p = point && project(point);
      if (!p) continue;
      const radius = displayRadius(body, p);
      const extent = Math.max(2, body.name === 'Saturn' ? radius * ringOuter : radius);
      if (p.x + extent >= 0 && p.x - extent <= width && p.y + extent >= 0 && p.y - extent <= height) {
        projected.push({...p, body, point, radius});
      }
    }
    projected.sort((a, b) => b.depth - a.depth);

    const glyphMode = styleName === 'glyph';
    visibleSpacecraftModel = null;
    for (const markerPoint of projected) {
      const {x, y, body, radius} = markerPoint;
      if (body === selected && (!body.track || radius < 11)) {
        ctx.beginPath();
        ctx.arc(x, y, radius + 5, 0, tau);
        ctx.strokeStyle = '#b7eee8';
        ctx.lineWidth = 1.5;
        ctx.stroke();
      }
      if (radius < 1.3) {
        drawLocator(markerPoint);
      } else if (glyphMode) {
        drawGlyph(markerPoint, radius);
      } else if (body.track) {
        if (!drawSpacecraft(markerPoint, radius, towardCamera)) drawLocator(markerPoint);
      } else {
        if (body.name === 'Saturn') drawSaturnRings(markerPoint, transform, false);
        drawSphere(markerPoint, radius, transform, positions);
        if (body.name === 'Saturn') drawSaturnRings(markerPoint, transform, true);
      }
    }

    if (!overlays.has('names')) return;
    const labels = [...projected].reverse();
    const selectedIndex = labels.findIndex(point => point.body === selected);
    if (selectedIndex > 0) labels.unshift(labels.splice(selectedIndex, 1)[0]);
    // Reserve label space for primaries before satellites, preserving selection
    // and depth order within each group. Keep the actual label bounds for picking.
    labels.sort((a, b) => Number(!!a.body.parent) - Number(!!b.body.parent));
    const placed = [];
    ctx.font = '12px system-ui, sans-serif';
    ctx.textBaseline = 'middle';
    labelShadows(placed, width, height);
    for (const marker of labels) {
      const {x, y, body, radius} = marker;
      // A distant label through a foreground disk can look like a transit.
      if (!glyphMode && projected.some(front => front.depth < marker.depth &&
          !front.body.track && Math.hypot(front.x-x, front.y-y) + radius <= front.radius)) continue;
      const labelWidth = ctx.measureText(body.name).width;
      const left = x + radius + 10 + labelWidth > width ? x - radius - 8 - labelWidth : x + radius + 8;
      if (y < 86 || y > height - 31 || left < 4) continue;
      if (placed.some(p => Math.abs(p.y - y) < 15 && p.left < left + labelWidth + 4 && p.right > left - 4)) continue;
      ctx.fillStyle = body === selected ? '#b7eee8' : '#dce7fa';
      ctx.strokeStyle = '#0b1321';
      ctx.lineWidth = 3;
      ctx.strokeText(body.name, left, y);
      ctx.fillText(body.name, left, y);
      marker.label = {left, right: left + labelWidth, y};
      placed.push(marker.label);
    }
  }

  function paint(at) {
    frame = 0;
    if (document.hidden) return;
    if (playback) advance(at);
    refreshObservation();
    visibleSurfaces.clear();
    paintScene();
    trimSurfaces();
    updateTime();
    updateZoomControl();
    let status = '', readout = '';
    if (focus) {
      status = focus.series && !position(focus)
        ? coverageText(focus)
        : view === 'observer' ? focus.name + (observation ? ' from Earth · Apparent, airless' : ' from Earth · Geometric estimate')
        : focus === earth ? 'Following Earth · Lunar shown'
        : 'Following ' + focus.name + (focus.parent ? ' · ' + focus.parent + ' system' : '')
          + (visibleSpacecraftModel ? ' · NASA ' + visibleSpacecraftModel + ' model'
            : materialFor(focus) ? ' · Illustrative surface' : '');
    }
    if (observedHorizon) {
      const {altitude, azimuth} = observation ?? observedHorizon;
      readout = 'Alt ' + altitude.toFixed(1) + '° · Az ' + azimuth.toFixed(1) + '°'
        + (altitude < horizonAltitude(azimuth) ? ' · Below horizon' : '');
    }
    if (dock) publish(at, status, readout);
    else {
      byId('camera-status').hidden = !focus;
      byId('camera-status').textContent = status;
      byId('observer-readout').hidden = !observedHorizon;
      byId('observer-readout').textContent = readout;
    }
    if (playback) invalidate();
  }

  function updateViewControls() {
    if (dock) return invalidate();
    byId('whole').setAttribute('aria-pressed', view === 'whole');
    byId('inner').setAttribute('aria-pressed', view === 'inner');
    byId('earth-view').setAttribute('aria-pressed', view === 'observer');
    byId('observer-site').hidden = view !== 'observer';
    closeBodyChoices();
    const atlasButton = byId('atlas-handoff');
    const destination = selected && atlasDestinations.get(selected.name);
    atlasButton.hidden = !selected;
    atlasButton.disabled = !destination;
    atlasButton.textContent = selected ? 'Switch to Atlas · ' + selected.name : 'Switch to Atlas';
    atlasButton.title = destination ? 'Open ' + selected.name + ' Viewer'
      : 'Atlas has no Viewer for this body';
    byId('atlas-status').hidden = true;
    updateZoomControl();
    invalidate();
  }

  function showBodyChoices(query = '') {
    const filter = query.trim().toLowerCase();
    bodyMatches = [moon, ...bodies.filter(body => body !== moon)]
      .filter(body => filter ? body.name.toLowerCase().includes(filter)
        : body === moon || isSceneBodyVisible(body));
    bodyIndex = -1;
    bodyList.replaceChildren();
    for (const [index, body] of bodyMatches.entries()) {
      const option = document.createElement('div');
      option.id = 'body-option-' + index;
      option.role = 'option';
      option.dataset.index = index;
      option.setAttribute('aria-selected', 'false');
      option.textContent = body.name;
      if (!isSceneBodyVisible(body)) {
        const family = document.createElement('span');
        family.className = 'result-family';
        family.textContent = layerNames[body.layer ?? 'planets'];
        option.append(family);
      }
      bodyList.append(option);
    }
    if (!bodyMatches.length) {
      const empty = document.createElement('div');
      empty.role = 'option';
      empty.setAttribute('aria-disabled', 'true');
      empty.textContent = 'No matching bodies';
      bodyList.append(empty);
    }
    bodyList.scrollTop = 0;
    bodyList.hidden = false;
    bodyChoice.setAttribute('aria-expanded', 'true');
    bodyChoice.removeAttribute('aria-activedescendant');
    bodyToggle.setAttribute('aria-expanded', 'true');
    bodyToggle.setAttribute('aria-label', 'Hide body list');
  }

  function closeBodyChoices() {
    bodyList.hidden = true;
    bodyChoice.value = focus?.name ?? '';
    bodyChoice.setAttribute('aria-expanded', 'false');
    bodyChoice.removeAttribute('aria-activedescendant');
    bodyToggle.setAttribute('aria-expanded', 'false');
    bodyToggle.setAttribute('aria-label', 'Show body list');
  }

  function highlightBody(index) {
    if (!bodyMatches.length) return;
    if (bodyIndex >= 0) bodyList.children[bodyIndex].setAttribute('aria-selected', 'false');
    bodyIndex = clamp(index, 0, bodyMatches.length - 1);
    const option = bodyList.children[bodyIndex];
    option.setAttribute('aria-selected', 'true');
    bodyChoice.setAttribute('aria-activedescendant', option.id);
    option.scrollIntoView({block: 'nearest'});
  }

  function chooseBody(body) {
    if (!body) return;
    for (const layer of [body.layer ?? 'planets', body.requiredLayer]) {
      if (layer) enableLayer(layer);
    }
    readChecks(activeLayers, 'layers');
    if (view === 'observer' && body !== earth) selectEarthView(body);
    else focusBody(body);
  }

  bodyToggle?.addEventListener('pointerdown', event => event.preventDefault());
  bodyToggle?.addEventListener('click', () => {
    if (bodyList.hidden) {
      bodyChoice.focus();
      bodyChoice.select();
      showBodyChoices();
    } else closeBodyChoices();
  });
  bodyChoice?.addEventListener('focus', () => bodyChoice.select());
  bodyChoice?.addEventListener('input', () => showBodyChoices(bodyChoice.value));
  bodyChoice?.addEventListener('keydown', event => {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (bodyList.hidden) showBodyChoices();
      highlightBody(event.key === 'ArrowDown' ? bodyIndex + 1
        : bodyIndex < 0 ? bodyMatches.length - 1 : bodyIndex - 1);
    } else if (event.key === 'Enter' && !bodyList.hidden) {
      event.preventDefault();
      chooseBody(bodyMatches[Math.max(0, bodyIndex)]);
    } else if (event.key === 'Escape' && !bodyList.hidden) {
      event.preventDefault();
      closeBodyChoices();
    }
  });
  bodyList?.addEventListener('pointerdown', event => event.preventDefault());
  bodyList?.addEventListener('click', event => {
    const option = event.target.closest('[data-index]');
    if (option) chooseBody(bodyMatches[Number(option.dataset.index)]);
  });
  byId('body-picker')?.addEventListener('focusout', event => {
    if (!event.currentTarget.contains(event.relatedTarget)) closeBodyChoices();
  });

  function applyLayers() {
    readChecks(activeLayers, 'layers');
    if (focus && !isLayerVisible(focus)) {
      focusBody(null);
    } else {
      if (selected && !isLayerVisible(selected)) selected = null;
      if (autoFitWhole) distance = fitWholeSystem();
      updateViewControls();
    }
  }

  function applyOverlays() {
    readChecks(overlays, 'chart-elements', 'overlays');
    if (autoFitWhole) distance = fitWholeSystem();
    invalidate();
  }

  function enableLayer(layer) {
    if (dock) activeLayers.add(layer);
    else byId('layers').querySelector('[value="' + layer + '"]').checked = true;
  }

  function readChecks(target, ...groups) {
    if (dock) return;
    target.clear();
    for (const group of groups) {
      for (const check of byId(group).querySelectorAll('input:checked')) target.add(check.value);
    }
  }

  function setChecks(group, checked, apply) {
    for (const check of byId(group).querySelectorAll('input[type="checkbox"]')) check.checked = checked;
    apply();
  }

  byId('layers')?.addEventListener('change', applyLayers);
  byId('overlays')?.addEventListener('change', applyOverlays);
  byId('chart-elements')?.addEventListener('change', applyOverlays);
  byId('show-objects')?.addEventListener('click', () => setChecks('layers', true, applyLayers));
  byId('hide-objects')?.addEventListener('click', () => setChecks('layers', false, applyLayers));
  byId('show-overlays')?.addEventListener('click', () => setChecks('overlays', true, applyOverlays));
  byId('hide-overlays')?.addEventListener('click', () => setChecks('overlays', false, applyOverlays));
  byId('show-elements')?.addEventListener('click', () => setChecks('chart-elements', true, applyOverlays));
  byId('hide-elements')?.addEventListener('click', () => setChecks('chart-elements', false, applyOverlays));
  byId('reset-elements')?.addEventListener('click', () => {
    for (const check of byId('chart-elements').querySelectorAll('input[type="checkbox"]')) {
      check.checked = check.defaultChecked;
    }
    const bodySize = byId('body-size');
    bodySize.value = bodySize.defaultValue;
    bodySize.dispatchEvent(new Event('input'));
    applyOverlays();
  });
  function setBodyStyle(style) {
    styleName = style;
    if (dock) return invalidate();
    byId('body-style').value = style;
    byId('photo-status').hidden = style !== 'glyph';
    invalidate();
  }
  bind('body-style', 'change', setBodyStyle);
  function setBodySize(value) {
    markerScale = 2 ** (Number(value) / 4);
    if (dock) return invalidate();
    const text = markerScale.toFixed(2) + '×';
    byId('body-size').value = value;
    byId('body-size-value').textContent = text;
    byId('body-size').setAttribute('aria-valuetext', text);
    byId('scale-legend').textContent = markerScale === 1
      ? 'Linear distances · Disks to scale · Tiny bodies marked with points'
      : 'Linear distances · Disk size ' + text + ' · Tiny bodies marked with points';
    invalidate();
  }
  bind('body-size', 'input', setBodySize);
  bind('shadow-example', 'change', target => {
    if (!target) return;
    setBodyStyle('sphere');
    enableLayer('planets');
    enableLayer('moon');
    // The projected shadows use physical radii. Match their scale for close-ups.
    if (target !== 'Lunar') setBodySize(0);
    if (dock) overlays.add('shadows');
    else byId('overlays').querySelector('[value="shadows"]').checked = true;
    applyLayers();
    applyOverlays();
    seek(shadowExamples.get(target));
    if (target === 'Lunar') {
      selectEarthView(moon);
    } else {
      const body = bodyByName.get(target);
      focusBody(body);
      distance = 3.5 * radiusAu(body);
      const sunward = normalized(position(body).map(value => -value));
      yaw = Math.atan2(sunward[0], sunward[1]);
      pitch = -Math.asin(sunward[2]);
    }
    if (!dock) byId('shadow-example').value = '';
  });

  function fitWholeSystem() {
    let fit = overlays.has('kuiper') ? 125 : 80;
    for (const body of bodies) {
      if (!body.layer || body.parent || !isLayerVisible(body)) continue;
      const point = position(body);
      if (point) fit = Math.max(fit, 2.5 * Math.hypot(...point));
    }
    return Math.min(fit, farDistance);
  }

  function setView(next) {
    view = next;
    focus = null;
    autoFitWhole = next === 'whole';
    distance = autoFitWhole ? fitWholeSystem() : 4.2;
    updateViewControls();
  }

  function focusBody(body) {
    selected = body;
    if (!body) {
      setView('whole');
      return;
    }
    if (body === moon && !isLayerVisible(moon)) {
      enableLayer('moon');
      readChecks(activeLayers, 'layers');
    }
    view = 'body';
    focus = body;
    autoFitWhole = false;
    const satellites = bodies.filter(satellite => satellite.parent === body.name && isSceneBodyVisible(satellite));
    distance = satellites.length ? 3.5 * Math.max(...satellites.map(satellite => satellite.orbitRadius))
      : 12 * radiusAu(body);
    updateViewControls();
  }

  bind('whole', 'click', () => setView('whole'));
  bind('inner', 'click', () => setView('inner'));
  async function openAtlas() {
    if (!selected || !atlasDestinations.has(selected.name)) return;
    pause();
    const body = selected.name;
    if (dock) {
      bridge.postMessage({body, utc: Math.round(instant)});
      return;
    }
    try {
      await clockSession.applyToViewer(instant);
      location.assign(atlasDestinations.get(body));
    } catch (error) {
      byId('atlas-status').textContent = error.message;
      byId('atlas-status').hidden = false;
    }
  }
  bind('atlas-handoff', 'click', openAtlas);
  bind('atlas-offer-button', 'click', openAtlas);
  function selectEarthView(target = selected) {
    const body = target && target !== earth ? target : moon;
    const openSite = view !== 'observer';
    focusBody(body);
    view = 'observer';
    const point = position(body);
    const range = point ? Math.hypot(...subtract(point, observerAxes().station)) : 1;
    opticalZoom = Math.max(1, .17 * range / radiusAu(body));
    observerOpticalLimit = Math.max(opticalZoom, .43 * range / radiusAu(body));
    if (!dock && openSite) byId('observer-site').open = true;
    updateViewControls();
  }
  bind('earth-view', 'click', () => {
    if (view === 'observer') focusBody(focus);
    else selectEarthView();
  });
  bind('reset', 'click', () => {
    yaw = -.25;
    pitch = .88;
    focusBody(null);
  });

  function rotate(dx, dy) {
    if (view === 'observer') return;
    markCameraMotion();
    yaw -= dx * .009;
    pitch = clamp(pitch + dy * .009, -Math.PI / 2, Math.PI / 2);
    invalidate();
  }

  let zoomState;
  const zoomSlider = byId('camera-zoom');

  function updateZoomControl() {
    const fromEarth = view === 'observer';
    const span = fromEarth ? Math.log(observerOpticalLimit) : Math.log(farDistance / orbitLimit());
    const offset = fromEarth ? Math.log(opticalZoom) : Math.log(farDistance / distance);
    const max = Math.ceil(span / zoomStep);
    const value = offset >= span ? max : Math.round(offset / zoomStep);
    const distanceKm = distance * kmPerAu;
    const text = fromEarth ? opticalZoom.toLocaleString('en', {maximumSignificantDigits: 3}) + '× from Earth'
      : distance >= .01 ? distance.toLocaleString('en', {maximumSignificantDigits: 3}) + ' AU'
      : distanceKm >= 1 ? distanceKm.toPrecision(3) + ' km'
      : (distanceKm * 1000).toPrecision(3) + ' m';
    const destination = focus && atlasDestinations.get(focus.name);
    const closest = fromEarth ? opticalZoom >= observerOpticalLimit : distance <= orbitLimit();
    if (dock) {
      zoomState = {max, value, text, offer: Boolean(destination && closest)};
      return;
    }
    zoomSlider.max = max;
    zoomSlider.value = value;
    byId('zoom-value').textContent = text;
    zoomSlider.setAttribute('aria-valuetext', text);
    const offer = byId('atlas-offer');
    offer.hidden = !destination || !closest;
    if (!offer.hidden) {
      const button = byId('atlas-offer-button');
      const label = 'Switch to Atlas · ' + focus.name;
      if (button.textContent !== label) button.textContent = label;
    }
  }

  function zoom(steps) {
    markCameraMotion();
    const factor = Math.exp(steps * zoomStep);
    autoFitWhole = false;
    if (view === 'observer') opticalZoom = clamp(opticalZoom * factor, 1, observerOpticalLimit);
    else distance = clamp(distance / factor, orbitLimit(), farDistance);
    invalidate();
  }
  bind('camera-zoom', 'input', value => {
    markCameraMotion();
    const logarithmicStep = Number(value);
    autoFitWhole = false;
    if (view === 'observer') opticalZoom = clamp(Math.exp(logarithmicStep * zoomStep), 1, observerOpticalLimit);
    else distance = clamp(farDistance * Math.exp(-logarithmicStep * zoomStep), orbitLimit(), farDistance);
    invalidate();
  });
  bind('zoom-in', 'click', () => zoom(1));
  bind('zoom-out', 'click', () => zoom(-1));

  function pickBody(x, y) {
    // Use this frame's label layout. An unresolved moon must never steal a
    // click on its planet just because it is closer to the camera.
    const names = overlays.has('names');
    const hits = [...projected].reverse().filter(p =>
      Math.hypot(p.x - x, p.y - y) <= Math.max(10, p.radius + 3));
    if (names) {
      const named = hits.find(p => p.label);
      if (named) return named.body;
      const text = projected.find(p => p.label && x >= p.label.left && x <= p.label.right
        && Math.abs(y - p.label.y) <= 7);
      if (text) return text.body;
      return hits.find(p => !p.body.parent)?.body;
    }
    // With annotations disabled, keep separated moons pickable and let the
    // planet win when their small markers are indistinguishable.
    return hits.find(p => !p.body.parent || !hits.some(parent => parent.body.name === p.body.parent
      && Math.hypot(parent.x - p.x, parent.y - p.y) < 10))?.body;
  }

  canvas.addEventListener('pointerdown', event => {
    if (pointer || event.button !== 0) return;
    canvas.setPointerCapture(event.pointerId);
    pointer = {id: event.pointerId, x: event.offsetX, y: event.offsetY, drag: false};
  });
  canvas.addEventListener('pointermove', event => {
    if (event.pointerId !== pointer?.id) return;
    const dx = event.offsetX - pointer.x;
    const dy = event.offsetY - pointer.y;
    if (!pointer.drag && Math.hypot(dx, dy) < 4) return;
    Object.assign(pointer, {x: event.offsetX, y: event.offsetY, drag: true});
    rotate(dx, dy);
  });
  canvas.addEventListener('pointerup', event => {
    if (event.pointerId !== pointer?.id) return;
    if (!pointer.drag) {
      const body = pickBody(event.offsetX, event.offsetY);
      if (body && view !== 'observer') focusBody(body);
    } else invalidate();
    pointer = null;
  });
  canvas.addEventListener('lostpointercapture', event => {
    if (event.pointerId === pointer?.id) pointer = null;
  });
  canvas.addEventListener('wheel', event => {
    event.preventDefault();
    zoom(-Math.sign(event.deltaY));
  }, {passive: false});
  canvas.addEventListener('keydown', event => {
    switch (event.key) {
      case 'ArrowLeft': rotate(-18, 0); break;
      case 'ArrowRight': rotate(18, 0); break;
      case 'ArrowUp': rotate(0, -18); break;
      case 'ArrowDown': rotate(0, 18); break;
      case '+': case '=': zoom(1); break;
      case '-': zoom(-1); break;
      default: return;
    }
    event.preventDefault();
  });

  const profiles = byId('profiles');
  function setSite(site) {
    if (site && Number.isFinite(site.latitude) && Number.isFinite(site.longitude)) {
      observingSite = site;
      horizonLookup = null;
      horizonLookup = Array.from({length:360}, (_, i) => horizonAltitude(i));
      if (dock) siteLabel = 'N.I.N.A. · ' + site.latitude + '°, ' + site.longitude + '° · ' + site.elevation + ' m';
    } else {
      observingSite = {latitude:0, longitude:0, elevation:0};
      if (dock) siteLabel = 'Set the observing site in N.I.N.A. Using 0° N, 0° E.';
    }
    invalidate();
  }
  // Only low-rate state crosses the composition boundary. The render loop,
  // ephemeris and camera gestures stay local to the canvas.
  let revision = 0, lastSent = -Infinity, connected = false;
  function cameraState() {
    return {yaw, pitch, distance, opticalZoom, observerOpticalLimit, autoFitWhole};
  }

  function publish(at, status, readout) {
    if (!connected || ((playback || pointer?.drag) && at - lastSent < 100)) return;
    lastSent = at;
    bridge.postMessage({revision, state: {
      utc: Math.round(instant), playing: !!playback, rate, unit, tick: tickIndex(), ticks: ticks.length - 1,
      firstUtc: Math.round(ticks[0]), lastUtc: Math.round(ticks.at(-1)),
      view, focus: focus?.name ?? null, selected: selected?.name ?? null, status, readout, message,
      site: view === 'observer' ? siteLabel : '', zoom: zoomState,
      camera: cameraState(),
      layers: [...activeLayers], overlays: [...overlays], styleName, size: Math.round(4 * Math.log2(markerScale))
    }});
  }

  if (dock) {
    commands.set('pause', () => pause());
    commands.set('focus', name => chooseBody(bodyByName.get(name)));
    commands.set('utc', time => seek(time));
    commands.set('flags', flags => {
      activeLayers.clear();
      overlays.clear();
      for (const flag of flags) (Object.hasOwn(layerNames, flag) ? activeLayers : overlays).add(flag);
      applyLayers();
      applyOverlays();
    });
    commands.set('connect', state => {
      connected = true;
      if (!state) return;
      ({rate, unit, styleName, view} = state);
      ({yaw, pitch, distance, opticalZoom, observerOpticalLimit, autoFitWhole} = state.camera);
      focus = bodyByName.get(state.focus) ?? null;
      selected = bodyByName.get(state.selected) ?? null;
      markerScale = 2 ** (state.size / 4);
      seek(state.utc);
      commands.get('flags')([...state.layers, ...state.overlays]);
    });
    bridge.addEventListener('message', ({data}) => {
      if (commands.has(data.command)) {
        revision = data.revision;
        commands.get(data.command)(data.value);
        lastSent = -Infinity;
        invalidate();
      } else if ('latitude' in data) {
        setSite(data);
        document.body.style.background = data.background;
        canvas.style.filter = data.scheme === 'Night' ? 'url(#night)'
          : data.scheme === 'Enhanced' ? 'contrast(1.15) saturate(1.4)' : 'none';
      }
      else if (data.body === focus?.name && data.utc === Math.round(instant) && !playback && view === 'observer') {
        observation = data;
        invalidate();
      }
    });
    bridge.postMessage({ready:true, bodies:[moon, ...bodies.filter(b => b !== moon)].map(b => b.name)});
  } else {
    const style = document.createElement('link');
    style.rel = 'stylesheet';
    style.href = '/observing-profiles.css';
    document.head.append(style);
    clockSession = await import('/atlas-time.js');
    const {mountProfiles} = await import('/observing-profiles.js');
    const initialCamera = cameraState();
    function restoreScene(state) {
      // The observing profile belongs to the host. A return only restores the camera and instant.
      seek(state.instant);
      const pose = state.pose;
      const body = bodyByName.get(pose?.selected);
      const target = bodyByName.get(pose?.focus);
      const camera = pose?.camera;
      const valid = camera && ['whole','inner','body','observer'].includes(pose.view)
        && (['body','observer'].includes(pose.view) ? target && target === body : pose.focus === null)
        && (pose.selected === null || body)
        && [camera.yaw, camera.pitch, camera.distance, camera.opticalZoom, camera.observerOpticalLimit].every(Number.isFinite)
        && Math.abs(camera.pitch) <= Math.PI / 2 && camera.distance > 0 && camera.distance <= farDistance
        && camera.opticalZoom >= 1 && camera.opticalZoom <= camera.observerOpticalLimit
        && typeof camera.autoFitWhole === 'boolean';
      view = valid ? pose.view : 'whole';
      selected = valid && body || null;
      focus = valid && target || null;
      if (selected) {
        enableLayer(selected.layer ?? 'planets');
        if (selected.requiredLayer) enableLayer(selected.requiredLayer);
        readChecks(activeLayers, 'layers');
      }
      ({yaw, pitch, distance, opticalZoom, observerOpticalLimit, autoFitWhole} = valid ? camera : initialCamera);
      updateViewControls();
    }
    function saveScene() {
      pause();
      clockSession.saveClock(Math.round(instant), {
        pose: {view, focus: focus?.name ?? null, selected: selected?.name ?? null, camera: cameraState()}
      });
    }
    await Promise.all([
      clockSession.connectClock('orrery', restoreScene, saveScene),
      mountProfiles(profiles, setSite, true, profiles)
    ]);
  }
  byId('load-status').hidden = true;
  recenterScrub();
  new ResizeObserver(invalidate).observe(canvas);
  invalidate();
}

startScene().catch(error => {
  document.getElementById('load-status').textContent = 'Unable to load the Orrery. ' + error.message;
});

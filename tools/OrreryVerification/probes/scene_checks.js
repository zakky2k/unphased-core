  // MPL-2.0. Injected only into a disposable copy of startScene.
  const reference = __POSITIONS__;
  let panOrigin = null;
  let regressionStep = '';
  let jupiterCasters = [];
  const jupiterMarker = () => projected.find(p => p.body.name === 'Jupiter');

  function checkPositions() {
    let count = 0, missing = 0;
    for (const [name, rows] of Object.entries(reference.positions)) {
      const body = bodyByName.get(name === 'Moon' ? 'Lunar' : name);
      if (!body || rows.length !== reference.times.length) throw Error(name);
      rows.forEach((expected, i) => {
        const at = reference.times[i];
        const actual = position(body, at);
        count++;
        if (expected === null && actual === null) {
          missing++;
          return;
        }
        if (expected?.length !== 3 || actual?.length !== 3 ||
            !expected.every((v, axis) => Math.abs(v - actual[axis]) < 1e-12 && Number.isFinite(actual[axis]))) {
          throw Error('Position mismatch: ' + name + ' at ' + at);
        }
      });
    }
    if (count !== 66 || missing !== 25) throw Error('Incomplete position coverage');
  }

  function checkOffAxisDisks() {
    const saved = {instant, focus, view, yaw, pitch, distance, markerScale};
    const saturn = bodyByName.get('Saturn');
    const tethys = bodyByName.get('Tethys');
    try {
      view = 'body';
      focus = tethys;
      yaw = -.25;
      pitch = .88;
      markerScale = 1;
      distance = 12 * radiusAu(tethys);
      const width = 367, height = 136;
      // Saturn is nearly perpendicular to the sightline. Its angular radius
      // is only 11.4 degrees. Even the outer ring must miss this viewport.
      for (const utc of [Date.UTC(2026, 11, 28, 20, 19, 38), Date.UTC(2025, 2, 14, 18, 15)]) {
        instant = utc;
        const {project} = cameraProjector(width, height);
        const center = project(position(tethys));
        const radius = displayRadius(tethys, center);
        if (center.x !== width / 2 || center.y !== height / 2 ||
            !(Math.abs(radius - height / Math.sqrt(143)) < 1e-8))
          throw Error('Focused moon changed size or position');
        const planet = project(position(saturn));
        if (utc === Date.UTC(2025, 2, 14, 18, 15)) {
          if (planet) throw Error('Expected Saturn behind camera');
        } else if (!planet || !(planet.x - ringOuter * displayRadius(saturn, planet) > width)) {
          throw Error('Off-axis Saturn hides Tethys');
        }
      }

      // Synthetic camera coordinates with the same physical Saturn radius.
      // An aligned foreground disc must still cover the centre. Its limb
      // should cross the central ray precisely at one radius of lateral offset.
      focus = null;
      yaw = pitch = 0;
      const r = radiusAu(saturn);
      distance = 10 * r;
      const {project} = cameraProjector(width, height);
      const front = project([0, 5 * r, 0]);
      if (!(front.depth < distance && Math.abs(displayRadius(saturn, front) -
          height / Math.sqrt(24)) < 1e-8)) throw Error('Foreground disc size');
      for (const side of [-1, 1]) {
        for (const offset of [.99, 1.01]) {
          const p = project([side * offset * r, 5 * r, 0]);
          const covers = Math.abs(p.x - width / 2) < displayRadius(saturn, p);
          if (covers !== (offset < 1)) throw Error('Incorrect grazing occultation');
        }
      }
    } finally {
      ({instant, focus, view, yaw, pitch, distance, markerScale} = saved);
    }
  }

  function regression(action) {
    if (focus?.name !== 'Jupiter' || playback) throw Error('Expected paused Jupiter');
    switch (action) {
      case 'baseline':
        checkPositions();
        checkOffAxisDisks();
        if (instant !== 1741976100000 || jupiterCasters.join() !== 'Callisto,Io')
          throw Error('Unexpected Jupiter shadows at ' + instant + ': ' + jupiterCasters);
        break;
      case 'hold':
        break;
      case 'time':
        seek(instant + 125 * 60000);
        if (instant !== 1741983600000) throw Error('Time advance');
        break;
      case 'pan':
        panOrigin = jupiterMarker();
        if (!panOrigin) throw Error('Missing Jupiter');
        break;
      case 'zoom': {
        const point = jupiterMarker();
        if (!(Math.hypot(point.x - panOrigin.x - 80, point.y - panOrigin.y - 40) < 1e-5))
          throw Error('Camera offset');
        zoom(-Math.log(1.5) / zoomStep);
        break;
      }
      case 'rotate':
        rotate(-.25 / .009, 0);
        break;
      case 'finish':
        panOrigin = null;
        break;
      default: throw Error(action);
    }
    regressionStep = action;
    invalidate();
  }
  if (dock) commands.set('regression', regression);
  else window.regression = regression;

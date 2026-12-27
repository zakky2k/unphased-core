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

  function regression(action) {
    if (focus?.name !== 'Jupiter' || playback) throw Error('Expected paused Jupiter');
    switch (action) {
      case 'baseline':
        checkPositions();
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

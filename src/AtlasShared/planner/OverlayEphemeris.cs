// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations
#nullable disable warnings

using CosineKitty;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features.planner {
    internal static partial class OverlayEphemeris {
        internal static BodyIllumination PhaseAt(Body body, Site site, DateTimeOffset time) {
            var at = new AstroTime(time.UtcDateTime);
            var observer = new Observer(site.Lat, site.Lon, site.Elev);
            var target = Astronomy.Equator(body, at, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            var sunPosition = Astronomy.Equator(Body.Sun, at, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            var planetPosition = Astronomy.Horizon(at, observer, target.ra, target.dec, Refraction.None);
            var sun = Astronomy.Horizon(at, observer, sunPosition.ra, sunPosition.dec, Refraction.None);
            const double radians = Math.PI / 180;
            double azimuthDifference = (sun.azimuth - planetPosition.azimuth) * radians;
            double sunAltitude = sun.altitude * radians;
            double planetAltitude = planetPosition.altitude * radians;
            // Project the Sun onto the planet's local sky plane. Positive X follows increasing
            // azimuth, and the screen's Y is down. The phase geometry starts lit on the right.
            double right = Math.Cos(sunAltitude) * Math.Sin(azimuthDifference);
            double up = Math.Cos(planetAltitude) * Math.Sin(sunAltitude)
                - Math.Sin(planetAltitude) * Math.Cos(sunAltitude) * Math.Cos(azimuthDifference);
            // The lunar phase angle uses the observer-to-Moon and Moon-to-Sun vectors.
            // The observer-to-Moon vector points away from the observer, reversing the cosine.
            double fraction = body == Body.Moon
                ? (1 - Math.Cos(Astronomy.AngleBetween(target.vec, sunPosition.vec - target.vec) * radians)) / 2
                : Astronomy.Illumination(body, at).phase_fraction;
            return new BodyIllumination(fraction, Math.Atan2(-up, right) / radians);
        }

    }
}

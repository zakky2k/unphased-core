// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Numerics;
using CosineKitty;

namespace Zakfo.Unphased.Core;

/// <summary>Apparent viewing geometry in the Moon's mean body-fixed frame.</summary>
public readonly record struct LunarAtlasGeometry(
    Vector3 Observer, Vector3 Sun, Vector3 North, Vector3 Horizon, Vector3 EquatorialNorth,
    double ObserverDistanceKm) {
    public const double RadiusKm = 1737.4;
    private const double AuKm = 149597870.7;
    private const double LightAuPerDay = 173.1446326846693;
    private const double Radians = Math.PI / 180;

    public double IlluminatedFraction => (1 + Math.Clamp(Vector3.Dot(Observer, Sun), -1, 1)) / 2.0;

    /// <summary>Mean synodic month, new moon to new moon.</summary>
    public const double SynodicMonthDays = 29.530588853;

    /// <summary>
    /// Elongation of the Moon from the Sun as seen from Earth, measured
    /// counter-clockwise about the ecliptic north - the +Z axis of the body-fixed
    /// axes this record stores (prime meridian, east, pole). The record holds the
    /// two rays from the Moon, so atan2 first measures the signed phase angle at
    /// the Moon, Sun-ray to Earth-ray. The wanted angle sits at Earth's end
    /// instead, between the ray to the Sun - parallel to the Moon's, the Sun being
    /// 390 distances away for every one Earth is - and the reverse of the Earth
    /// ray; that turns the phase angle into its supplement, Elongation = 180 + A.
    /// The Moon orbits prograde, so the angle grows through the cycle: 0 new, 90
    /// first quarter, 180 full, 270 last quarter - under 180 is waxing, over 180
    /// waning. Both directions sit within a couple of degrees of the lunar
    /// equator, so sweeping in-plane measures the elongation in longitude to that
    /// accuracy - well inside the 22.5 degrees of slack the phase names allow.
    /// </summary>
    public double ElongationDegrees {
        get {
            double z = Sun.X * Observer.Y - Sun.Y * Observer.X;   // (Sun x Observer) . pole
            double angle = Math.Atan2(z, Vector3.Dot(Sun, Observer)) / Radians + 180;
            return angle < 0 ? angle + 360 : angle;
        }
    }

    /// <summary>Days since the last new moon, on the mean synodic month.</summary>
    public double PhaseAgeDays => ElongationDegrees / 360 * SynodicMonthDays;

    /// <summary>How wide the Moon looks from this site, in arcminutes.</summary>
    public double AngularDiameterArcMinutes =>
        2 * Math.Asin(Math.Clamp(RadiusKm / ObserverDistanceKm, 0, 1)) / Radians * 60;

    /// <summary>The eight named phases, in 45-degree bins centred on the cardinal ones.</summary>
    public string PhaseName => PhaseNames[(int)((((ElongationDegrees + 22.5) % 360) + 360) % 360 / 45)];
    private static readonly string[] PhaseNames = {
        "New Moon", "Waxing Crescent", "First Quarter", "Waxing Gibbous",
        "Full Moon", "Waning Gibbous", "Last Quarter", "Waning Crescent" };

    public static LunarAtlasGeometry Calculate(DateTimeOffset instant, Site site) =>
        CalculateBody(instant, site, Body.Moon, out _);

    public static LunarAtlasGeometry CalculateMars(DateTimeOffset instant, Site site, out double solarRadius, bool globe = false) =>
        CalculateBody(instant, site, Body.Mars, out solarRadius, globe);

    public static LunarAtlasGeometry CalculateMercury(DateTimeOffset instant, Site site, out double solarRadius, bool globe = false) =>
        CalculateBody(instant, site, Body.Mercury, out solarRadius, globe);

    public static LunarAtlasGeometry CalculateTitan(DateTimeOffset instant, Site site) =>
        CalculateBody(instant, site, Body.Saturn, out _, moon: Satellite.Titan);

    // Approximate sight line to Saturn, evaluated with the IAU Enceladus pole and
    // prime meridian at emission (NAIF pck00011, BODY602). For visualisation only.
    public static LunarAtlasGeometry CalculateEnceladus(DateTimeOffset instant, Site site) =>
        CalculateBody(instant, site, Body.Saturn, out _, moon: Satellite.Enceladus);

    // Jupiter approximates the sight line. Evaluate Io's own rotation at emission.
    public static LunarAtlasGeometry CalculateIo(DateTimeOffset instant, Site site) =>
        CalculateBody(instant, site, Body.Jupiter, out _, moon: Satellite.Io);

    public static LunarAtlasGeometry CalculateEuropa(DateTimeOffset instant, Site? site) =>
        CalculateBody(instant, site ?? default, Body.Jupiter, out _, moon: Satellite.Europa, geocentric: site is null);

    public static LunarAtlasGeometry CalculateGanymede(DateTimeOffset instant, Site? site) =>
        CalculateBody(instant, site ?? default, Body.Jupiter, out _, moon: Satellite.Ganymede, geocentric: site is null);

    public static LunarAtlasGeometry CalculateCallisto(DateTimeOffset instant, Site? site) =>
        CalculateBody(instant, site ?? default, Body.Jupiter, out _, moon: Satellite.Callisto, geocentric: site is null);

    public static LunarAtlasGeometry CalculateVenus(DateTimeOffset instant, Site site) =>
        CalculateBody(instant, site, Body.Venus, out _);

    public static LunarAtlasGeometry CalculateIceGiant(DateTimeOffset instant, Site site, string body) =>
        CalculateBody(instant, site, body switch {
            "uranus" => Body.Uranus, "neptune" => Body.Neptune,
            _ => throw new ArgumentOutOfRangeException(nameof(body))
        }, out _);

    public static LunarAtlasGeometry CalculateJupiter(DateTimeOffset instant, Site site) =>
        CalculateBody(instant, site, Body.Jupiter, out _);

    // A null site selects the geocentre for comparisons with Horizons 500@399.
    public static LunarAtlasGeometry CalculateSaturn(DateTimeOffset instant, Site? site, out double solarRadius) =>
        CalculateBody(instant, site ?? default, Body.Saturn, out solarRadius, geocentric: site is null);

    private enum Satellite { None, Enceladus, Io, Europa, Ganymede, Callisto, Titan }

    private static LunarAtlasGeometry CalculateBody(DateTimeOffset instant, Site site, Body body, out double solarRadius, bool globe = false, Satellite moon = Satellite.None, bool geocentric = false) {
        var time = new AstroTime(instant.UtcDateTime);
        var observer = new Observer(site.Lat, site.Lon, site.Elev);
        var station = Astronomy.ObserverVector(time, observer, EquatorEpoch.J2000);
        var earth = Astronomy.HelioVector(Body.Earth, time);
        var receiver = geocentric ? earth : earth + station;
        var emission = time;
        AstroVector Position(AstroTime at) => body == Body.Moon
            ? Astronomy.HelioVector(Body.Earth, at) + Astronomy.GeoMoon(at)
            : Astronomy.HelioVector(body, at);
        var position = Position(time);
        // The endpoints share heliocentric axes, but have different timestamps.
        AstroVector ToReceiver(AstroVector from) =>
            new(receiver.x - from.x, receiver.y - from.y, receiver.z - from.z, from.t);
        // A free globe shows the local instant. Earth-facing Photo
        // follows the light received at the observatory at that instant.
        for (int i = 0; i < (globe ? 0 : 2); i++) {
            emission = time.AddDays(-ToReceiver(position).Length() / LightAuPerDay);
            position = Position(emission);
        }
        solarRadius = Math.Asin(695700 / (position.Length() * AuKm));
        var toObserver = ToReceiver(position);
        // In the heliocentric frame the Sun is at the origin. The body pole and
        // prime meridian are evaluated at emission time, in the same J2000 frame.
        var axis = Astronomy.RotationAxis(body, emission);
        var pole = Unit(axis.north);
        double ra = axis.ra * 15 * Radians;
        double spin = axis.spin * Radians;
        if (moon == Satellite.Titan) {
            // NAIF pck00011 BODY606. Use the same Saturn sight line as Enceladus.
            ra = 39.4827 * Radians;
            double dec = 83.4279 * Radians;
            pole = new Vector3((float)(Math.Cos(dec) * Math.Cos(ra)),
                (float)(Math.Cos(dec) * Math.Sin(ra)), (float)Math.Sin(dec));
            spin = (186.5855 + 22.5769768 * emission.tt) % 360 * Radians;
        }
        // NAIF pck00011 BODY899 replaces the older prime meridian and spin rate.
        if (body == Body.Neptune) {
            double n = (357.85 + 52.316 * emission.tt / 36525) * Radians;
            spin = (249.978 + 541.1397757 * emission.tt - .48 * Math.Sin(n)) % 360 * Radians;
        }
        if (moon == Satellite.Enceladus) {
            double centuries = emission.tt / 36525;
            ra = (40.66 - .036 * centuries) * Radians;
            double dec = (83.52 - .004 * centuries) * Radians;
            pole = new Vector3((float)(Math.Cos(dec) * Math.Cos(ra)),
                (float)(Math.Cos(dec) * Math.Sin(ra)), (float)Math.Sin(dec));
            spin = (6.32 + 262.7318996 * emission.tt) % 360 * Radians;
        }
        if (moon == Satellite.Io) {
            // NAIF pck00011, BODY501, J3 and J4.
            double t = emission.tt / 36525;
            double j3 = (283.90 + 4850.7*t)*Radians, j4 = (355.80 + 1191.3*t)*Radians;
            ra = (268.05 - .009*t + .094*Math.Sin(j3) + .024*Math.Sin(j4))*Radians;
            double dec = (64.50 + .003*t + .040*Math.Cos(j3) + .011*Math.Cos(j4))*Radians;
            pole = new Vector3((float)(Math.Cos(dec)*Math.Cos(ra)), (float)(Math.Cos(dec)*Math.Sin(ra)), (float)Math.Sin(dec));
            spin = (200.39 + 203.4889538*emission.tt - .085*Math.Sin(j3) - .022*Math.Sin(j4)) % 360 * Radians;
        }
        if (moon == Satellite.Europa) {
            // NAIF pck00011, BODY502. Use the same light-time convention as Io.
            double t = emission.tt / 36525;
            double j4 = (355.80 + 1191.3*t)*Radians, j5 = (119.90 + 262.1*t)*Radians;
            double j6 = (229.80 + 64.3*t)*Radians, j7 = (352.25 + 2382.6*t)*Radians;
            ra = (268.08 - .009*t + 1.086*Math.Sin(j4) + .060*Math.Sin(j5) + .015*Math.Sin(j6) + .009*Math.Sin(j7))*Radians;
            double dec = (64.51 + .003*t + .468*Math.Cos(j4) + .026*Math.Cos(j5) + .007*Math.Cos(j6) + .002*Math.Cos(j7))*Radians;
            pole = new Vector3((float)(Math.Cos(dec)*Math.Cos(ra)), (float)(Math.Cos(dec)*Math.Sin(ra)), (float)Math.Sin(dec));
            spin = (36.022 + 101.3747235*emission.tt - .980*Math.Sin(j4) - .054*Math.Sin(j5)
                    - .014*Math.Sin(j6) - .008*Math.Sin(j7)) % 360 * Radians;
        }
        if (moon == Satellite.Ganymede) {
            // NAIF pck00011 BODY503. Jupiter supplies only the approximate sight line.
            double t = emission.tt / 36525;
            double j4 = (355.80 + 1191.3*t)*Radians, j5 = (119.90 + 262.1*t)*Radians;
            double j6 = (229.80 + 64.3*t)*Radians;
            ra = (268.20 - .009*t - .037*Math.Sin(j4) + .431*Math.Sin(j5) + .091*Math.Sin(j6))*Radians;
            double dec = (64.57 + .003*t - .016*Math.Cos(j4) + .186*Math.Cos(j5) + .039*Math.Cos(j6))*Radians;
            pole = new Vector3((float)(Math.Cos(dec)*Math.Cos(ra)), (float)(Math.Cos(dec)*Math.Sin(ra)), (float)Math.Sin(dec));
            spin = (44.064 + 50.3176081*emission.tt + .033*Math.Sin(j4) - .389*Math.Sin(j5)
                    - .082*Math.Sin(j6)) % 360 * Radians;
        }
        if (moon == Satellite.Callisto) {
            // NAIF pck00011 BODY504. J8 is distinct from Europa's J7.
            double t = emission.tt / 36525;
            double j5 = (119.90 + 262.1*t)*Radians, j6 = (229.80 + 64.3*t)*Radians;
            double j8 = (113.35 + 6070.0*t)*Radians;
            ra = (268.72 - .009*t - .068*Math.Sin(j5) + .590*Math.Sin(j6) + .010*Math.Sin(j8))*Radians;
            double dec = (64.83 + .003*t - .029*Math.Cos(j5) + .254*Math.Cos(j6) - .004*Math.Cos(j8))*Radians;
            pole = new Vector3((float)(Math.Cos(dec)*Math.Cos(ra)), (float)(Math.Cos(dec)*Math.Sin(ra)), (float)Math.Sin(dec));
            spin = (259.51 + 21.5710715*emission.tt + .061*Math.Sin(j5) - .533*Math.Sin(j6)
                    - .009*Math.Sin(j8)) % 360 * Radians;
        }
        var node = new Vector3((float)-Math.Sin(ra), (float)Math.Cos(ra), 0);
        var equator = Vector3.Cross(pole, node);
        var prime = node * (float)Math.Cos(spin) + equator * (float)Math.Sin(spin);
        var east = Vector3.Cross(pole, prime);

        Vector3 BodyFixed(AstroVector direction) {
            var unit = Unit(direction);
            return Vector3.Normalize(new(Vector3.Dot(unit, prime), Vector3.Dot(unit, east), Vector3.Dot(unit, pole)));
        }

        var view = BodyFixed(toObserver);
        var north = Vector3.Normalize(Project(Vector3.UnitZ, view));
        var zenith = BodyFixed(Astronomy.RotateVector(Astronomy.Rotation_HOR_EQJ(time, observer),
            new AstroVector(0, 0, 1, time)));
        var equatorialPole = BodyFixed(Astronomy.RotateVector(Astronomy.Rotation_EQD_EQJ(time),
            new AstroVector(0, 0, 1, time)));
        return new(view, BodyFixed(new AstroVector(-position.x, -position.y, -position.z, emission)),
            north, HorizonUp(zenith, view, north), Vector3.Normalize(Project(equatorialPole, view)),
            toObserver.Length() * AuKm);
    }

    private static Vector3 Unit(AstroVector v) => Vector3.Normalize(new((float)v.x, (float)v.y, (float)v.z));
    private static Vector3 Project(Vector3 v, Vector3 observer) => v - Vector3.Dot(v, observer) * observer;

    internal static Vector3 HorizonUp(Vector3 zenith, Vector3 view, Vector3 north) {
        var projected = Project(zenith, view);
        float distance = projected.Length();
        // At zenith/nadir the parallactic angle is undefined. Fade toward lunar
        // north within half a degree, damping all directions at the singularity.
        float blend = Math.Clamp(distance / 0.008726535f, 0, 1);
        if (blend >= 1) return projected / distance;
        var right = Vector3.Cross(north, view);
        float angle = MathF.Atan2(Vector3.Dot(projected, right), Vector3.Dot(projected, north));
        angle *= blend * blend * (3 - 2 * blend);
        return north * MathF.Cos(angle) + right * MathF.Sin(angle);
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations
#nullable disable warnings

using Body = CosineKitty.Body;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Zakfo.Unphased.Features.planner {
    public enum PlanetGlyphStyle { Basic, Phase, Detailed, Photorealistic }

    internal readonly record struct BodyIllumination(double Fraction, double BrightSideDegrees);

    // The standalone helper can render the same artwork without loading N.I.N.A. astrometry.
    internal static class PlanetArtwork {
        public static Geometry MoonPhaseGeometry(double cx, double cy, double r, double illum, bool litOnRight) {
            double f = Math.Clamp(illum, 0.0, 1.0);
            if (f >= 0.999) return new EllipseGeometry(new Point(cx, cy), r, r);
            double halfWidth = r * Math.Abs(1 - 2 * f);
            var top = new Point(cx, cy - r);
            var bottom = new Point(cx, cy + r);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open()) {
                ctx.BeginFigure(top, true, true);
                ctx.ArcTo(bottom, new Size(r, r), 0, false, Sweep(litOnRight), true, false);
                bool gibbous = f > 0.5;
                ctx.ArcTo(top, new Size(halfWidth, r), 0, false, Sweep(gibbous ? litOnRight : !litOnRight), true, false);
            }
            geo.Freeze();
            return geo;
        }

        /// <summary>Clockwise in WPF's y-down space, which is what the screen shows.</summary>
        private static SweepDirection Sweep(bool clockwise) =>
            clockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise;

        internal static Geometry IlluminatedDisc(Point centre, double radius, BodyIllumination? phase) {
            if (phase == null || phase.Value.Fraction >= .999) return new EllipseGeometry(centre, radius, radius);
            if (phase.Value.Fraction <= .01) return null;
            var mask = MoonPhaseGeometry(centre.X, centre.Y, radius, phase.Value.Fraction, true).Clone();
            mask.Transform = new RotateTransform(phase.Value.BrightSideDegrees, centre.X, centre.Y);
            return mask;
        }

        private static readonly Typeface SymbolTypeface = new("Segoe UI Symbol");

        internal static void Draw(DrawingContext dc, Body body, Point centre, double radius,
            Brush ink, Brush background, PlanetGlyphStyle style, BodyIllumination? phase, bool night, double pixelsPerDip,
            double altitude = double.PositiveInfinity) {
            if (style == PlanetGlyphStyle.Photorealistic && radius >= 6 &&
                PhotorealisticGlyphs.DrawSolarBody(dc, body, centre, radius, ink, background, phase, night, altitude)) return;
            if (style is PlanetGlyphStyle.Basic or PlanetGlyphStyle.Photorealistic) {
                DrawSymbol(dc, body, centre, radius, ink, background, pixelsPerDip);
                return;
            }
            bool detailed = style == PlanetGlyphStyle.Detailed;
            var (surface, feature, highlight) = detailed ? BodyColours(body, night) : (ink, background, ink);
            var outline = new Pen(ink, 0.75);
            if (body == Body.Saturn) DrawRings(dc, centre, radius, highlight, false);
            dc.DrawEllipse(background, outline, centre, radius, radius);
            var lit = IlluminatedDisc(centre, radius, phase);
            if (lit != null) {
                dc.DrawGeometry(surface, null, lit);
                if (detailed) {
                    dc.PushClip(lit);
                    DrawDiscDetails(dc, body, centre, radius, feature, highlight);
                    dc.Pop();
                }
            }
            if (body == Body.Saturn) DrawRings(dc, centre, radius, highlight, true);
        }

        private static void DrawSymbol(DrawingContext dc, Body body, Point centre, double radius,
            Brush ink, Brush background, double pixelsPerDip) {
            string symbol = body switch {
                Body.Sun => "☉",
                Body.Mercury => "☿",
                Body.Venus => "♀",
                Body.Mars => "♂",
                Body.Jupiter => "♃",
                Body.Saturn => "♄",
                Body.Uranus => "♅",
                Body.Neptune => "♆",
                _ => "☽"
            };
            var text = new FormattedText(symbol, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                SymbolTypeface, radius * 2, ink, pixelsPerDip);
            var geometry = text.BuildGeometry(new Point());
            var bounds = geometry.Bounds;
            dc.DrawEllipse(background, null, centre, radius + .5, radius + .5);
            if (bounds.IsEmpty) return;
            double scale = 1.8 * radius / Math.Max(bounds.Width, bounds.Height);
            dc.PushTransform(new MatrixTransform(scale, 0, 0, scale,
                centre.X - (bounds.X + bounds.Width / 2) * scale, centre.Y - (bounds.Y + bounds.Height / 2) * scale));
            dc.DrawGeometry(ink, null, geometry);
            dc.Pop();
        }

        private static void DrawRings(DrawingContext dc, Point centre, double radius, Brush ink, bool front) {
            dc.PushTransform(new RotateTransform(-23, centre.X, centre.Y));
            if (front) dc.PushClip(new RectangleGeometry(new Rect(centre.X - 1.65 * radius, centre.Y, 3.3 * radius, radius)));
            dc.DrawEllipse(null, new Pen(ink, radius * .16), centre, radius * 1.45, radius * .40);
            if (front) dc.Pop();
            dc.Pop();
        }

        private static (Brush Surface, Brush Feature, Brush Highlight) BodyColours(Body body, bool night) {
            var (surface, feature, highlight) = body switch {
                Body.Sun => (0xF6AB40, 0xA65320, 0xFFD97A),
                Body.Mercury => (0xACA299, 0x716560, 0xD8CEC3),
                Body.Venus => (0xE7C998, 0xBC925E, 0xFFF0C6),
                Body.Mars => (0xCA714A, 0x854739, 0xF5E9D9),
                Body.Jupiter => (0xE7BE96, 0xAA694D, 0xF4DDC0),
                Body.Saturn => (0xD9B178, 0x9F794F, 0xF5DEB0),
                Body.Uranus => (0x8BD4D1, 0x5BA6A8, 0xCCF0E9),
                Body.Neptune => (0x5983C4, 0x365A91, 0x9DBDE9),
                _ => (0xCDCDCF, 0x858690, 0xEBEBEE)
            };
            return (ArtworkBrush(surface, night), ArtworkBrush(feature, night), ArtworkBrush(highlight, night));
        }

        private static Brush ArtworkBrush(int rgb, bool night) {
            byte red = (byte)(rgb >> 16), green = (byte)(rgb >> 8), blue = (byte)rgb;
            if (night) {
                var luminance = .2126 * red + .7152 * green + .0722 * blue;
                return new SolidColorBrush(Color.FromRgb((byte)(55 + luminance * .72), 12, 11));
            }
            return new SolidColorBrush(Color.FromRgb(red, green, blue));
        }

        private static void DrawDiscDetails(DrawingContext dc, Body body, Point centre, double radius,
            Brush feature, Brush highlight) {
            void Spot(Brush brush, double x, double y, double rx, double ry) =>
                dc.DrawEllipse(brush, null, new Point(centre.X + x * radius, centre.Y + y * radius), rx * radius, ry * radius);
            switch (body) {
                case Body.Sun:
                    Spot(highlight, -.24, -.26, .48, .40);
                    Spot(feature, .30, .16, .13, .10);
                    Spot(feature, .47, .26, .08, .07);
                    Spot(highlight, -.31, .45, .19, .11);
                    break;
                case Body.Moon:
                case Body.Mercury:
                    Spot(feature, -.28, -.24, .32, .24);
                    Spot(feature, .34, .37, .20, .17);
                    Spot(feature, -.48, .48, .13, .11);
                    Spot(highlight, .32, -.42, .17, .13);
                    Spot(highlight, .31, .31, .11, .06);
                    break;
                case Body.Venus:
                    Spot(feature, -.15, -.29, 1.12, .13);
                    Spot(highlight, .12, -.20, 1.02, .12);
                    Spot(feature, -.18, .33, 1.05, .10);
                    Spot(highlight, .32, .4, .9, .09);
                    break;
                case Body.Mars:
                    Spot(feature, -.36, .20, .57, .21);
                    Spot(feature, .29, .40, .34, .14);
                    Spot(highlight, .05, -.87, .47, .19);
                    break;
                case Body.Jupiter:
                    Spot(feature, 0, -.36, 1.2, .12);
                    Spot(highlight, 0, -.08, 1.2, .10);
                    Spot(feature, 0, .28, 1.2, .15);
                    Spot(feature, .43, .41, .22, .12);
                    break;
                case Body.Saturn:
                    Spot(feature, 0, -.40, 1.2, .12);
                    Spot(highlight, 0, .28, 1.2, .10);
                    break;
                default:
                    Spot(feature, .05, .33, 1.05, .13);
                    Spot(highlight, -.15, -.45, .8, .08);
                    break;
            }
        }
    }
}

// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, you can obtain one at https://mozilla.org/MPL/2.0/.

#nullable enable annotations
#nullable disable warnings

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Zakfo.Unphased.Core;

namespace Zakfo.Unphased.Features {
    internal sealed record PrintLegendItem(string Label, Action<DrawingContext, Point> DrawMark) {
        internal static PrintLegendItem Line(string label, Brush ink, DashStyle dash = null, Brush background = null) =>
            new(label, (dc, p) => {
                if (background != null)
                    dc.DrawRoundedRectangle(background, null, new Rect(p.X - 14, p.Y - 6, 28, 12), 2, 2);
                dc.DrawLine(new Pen(ink, 1.6) { DashStyle = dash ?? DashStyles.Solid },
                    new Point(p.X - 12, p.Y), new Point(p.X + 12, p.Y));
            });

        internal static PrintLegendItem Patch(string label, Brush ink, Brush background = null) =>
            new(label, (dc, p) => {
                var sample = new Rect(p.X - 9, p.Y - 5, 18, 10);
                dc.DrawRectangle(background, null, sample);
                dc.DrawRectangle(ink, new Pen(Brushes.Gray, .7), sample);
            });

        internal static PrintLegendItem Symbol(string label, string symbol) =>
            new(label, (dc, p) => {
                var text = ChartPrint.Text(symbol, 14);
                dc.DrawText(text, new Point(p.X - text.Width / 2, p.Y - text.Height / 2));
            });
    }

    internal static partial class ChartPrint {
        private static readonly Typeface Body = new("Segoe UI");
        private static readonly Typeface Heading = new(new FontFamily("Segoe UI"), FontStyles.Normal,
            FontWeights.SemiBold, FontStretches.Normal);

        internal static FormattedText Text(string text, double size, bool heading = false) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                heading ? Heading : Body, size, Brushes.Black, 1);

    }
}

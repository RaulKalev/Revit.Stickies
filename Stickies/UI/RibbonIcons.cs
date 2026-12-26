using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Stickies.UI
{
    /// <summary>
    /// Ribbon images drawn in code, so they follow Revit's light/dark theme and match the weight of the Stickies icon:
    /// thin rounded strokes on a 32-unit grid (the Material Design glyphs were too heavy next to it).
    /// </summary>
    public static class RibbonIcons
    {
        /// <summary>The Markers button: an open eye (markers shown) or a struck-through eye (hidden).</summary>
        public static ImageSource Eye(bool open, int size, Color color) => Draw(size, color, (dc, pen) =>
        {
            dc.DrawGeometry(null, pen, Geometry.Parse("M 3,16 C 7,9.5 11.5,7 16,7 C 20.5,7 25,9.5 29,16 C 25,22.5 20.5,25 16,25 C 11.5,25 7,22.5 3,16 Z"));
            dc.DrawGeometry(null, pen, new EllipseGeometry(new Point(16, 16), 4.5, 4.5));
            if (!open) dc.DrawLine(pen, new Point(6, 27), new Point(26, 5));
        });

        /// <summary>The Add note button: a sheet with a folded corner and a plus.</summary>
        public static ImageSource AddNote(int size, Color color) => Draw(size, color, (dc, pen) =>
        {
            dc.DrawGeometry(null, pen, Geometry.Parse("M 19,27 L 7,27 C 5.9,27 5,26.1 5,25 L 5,7 C 5,5.9 5.9,5 7,5 L 25,5 C 26.1,5 27,5.9 27,7 L 27,19 L 19,27 Z M 19,27 L 19,21 C 19,19.9 19.9,19 21,19 L 27,19"));
            dc.DrawLine(pen, new Point(16, 9), new Point(16, 17));
            dc.DrawLine(pen, new Point(12, 13), new Point(20, 13));
        });

        private static ImageSource Draw(int size, Color color, Action<DrawingContext, Pen> draw)
        {
            var scale = size / 32.0;
            // Thin at 32 px; a little heavier than a straight scale-down at 16 px so it stays crisp.
            var pen = new Pen(new SolidColorBrush(color), size >= 32 ? 2.0 : 1.4 / scale)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(scale, scale));
                draw(dc, pen);
            }

            var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}

using System.Drawing;
using System.Drawing.Drawing2D;

namespace BatWatch
{
    /// <summary>The bat: in color by the clock, and on a dark plate as the icon of the program.</summary>
    public static class Mark
    {
        public static readonly Color Good = Color.FromArgb(0x4A, 0xDE, 0x80), Bad = Color.FromArgb(0xF9, 0xBE, 0x45), Off = Color.FromArgb(0x8A, 0x8D, 0x96);
        private static readonly Color Graphite = Color.FromArgb(0x24, 0x26, 0x2B);

        // The right half from the head to the tail, as curves of 4 points. The left half mirrors it. 0...1, from the top left.
        private static readonly float[][] Half =
        {
            new[] { .500f, .330f, .520f, .330f, .530f, .325f, .540f, .315f }, // top of the head
            new[] { .540f, .315f, .550f, .260f, .565f, .215f, .590f, .180f }, // ear
            new[] { .590f, .180f, .615f, .240f, .625f, .310f, .625f, .390f },
            new[] { .625f, .390f, .700f, .400f, .780f, .340f, .820f, .230f }, // shoulder, up to the wing's bend
            new[] { .820f, .230f, .920f, .290f, .990f, .430f, .995f, .640f }, // out and down to the wing's tip
            new[] { .995f, .640f, .940f, .560f, .860f, .550f, .800f, .640f }, // 3 scallops back to the body
            new[] { .800f, .640f, .750f, .570f, .670f, .580f, .625f, .700f },
            new[] { .625f, .700f, .580f, .680f, .530f, .730f, .500f, .830f }, // tail
        };

        public static Bitmap Draw(int size, Color color, bool plate)
        {
            var image = new Bitmap(size, size);
            using (var g = Graphics.FromImage(image))
            using (var bat = new GraphicsPath())
            using (var brush = new SolidBrush(color))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                if (plate) Plate(g, size);
                float side = plate ? size * .80f : size, at = (size - side) / 2, tall = plate ? 1 : 1.3f; // a little taller by the clock, where each pixel counts
                foreach (var c in Half) Add(bat, c, at, side, tall, false);
                for (var i = Half.Length - 1; i >= 0; i--) Add(bat, Half[i], at, side, tall, true);
                bat.CloseFigure();
                g.FillPath(brush, bat);
            }
            return image;
        }

        private static void Add(GraphicsPath path, float[] c, float at, float side, float tall, bool mirrored)
        {
            var p = new PointF[4];
            for (var i = 0; i < 4; i++)
                p[mirrored ? 3 - i : i] = new PointF(at + side * (mirrored ? 1 - c[i * 2] : c[i * 2]), at + side * (.5f + (c[i * 2 + 1] - .505f) * tall));
            path.AddBezier(p[0], p[1], p[2], p[3]);
        }

        private static void Plate(Graphics g, float size)
        {
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(Graphite))
            {
                float d = size * .46f, end = size - d;
                path.AddArc(0, 0, d, d, 180, 90);
                path.AddArc(end, 0, d, d, 270, 90);
                path.AddArc(end, end, d, d, 0, 90);
                path.AddArc(0, end, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
            }
        }
    }
}

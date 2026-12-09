using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Software renderer for the transparent overlay bitmap (premultiplied BGRA, DIP resolution).
    /// Reproduces the original Canvas drawing: soft white circles, landing particles, the
    /// smoothed accumulation curve and the snow ridges on the window edges.
    /// </summary>
    public unsafe class SnowRenderer
    {
        public int Width;
        public int Height;
        private IntPtr bits;

        private double[] top;    // per-column snow surface y
        private readonly List<double> samplesX = new List<double>();
        private readonly List<double> samplesY = new List<double>();

        private const int SnowAlpha = 230; // 0.9 * 255

        /// <summary>
        /// The colour of the snow: #EBF2FF, the same tint the GPU path uses. Pure white
        /// disappears on a light background.
        /// </summary>
        private const int SnowColorB = 255;
        private const int SnowColorG = 242;
        private const int SnowColorR = 235;

        [DllImport("msvcrt.dll", EntryPoint = "memset")]
        private static extern IntPtr memset(IntPtr dest, int c, IntPtr count);

        public SnowRenderer(IntPtr dibBits, int width, int height)
        {
            bits = dibBits;
            Resize(width, height);
        }

        public void Resize(int width, int height)
        {
            Width = width;
            Height = height;
            top = new double[width];
        }

        public void SetBits(IntPtr dibBits)
        {
            bits = dibBits;
        }

        public void Render(SnowEngine engine)
        {
            if (Environment.GetEnvironmentVariable("SNOW_FILL") == "1")
            {
                FillBytes(bits, 0x60, (long)Width * Height * 4);
                return;
            }
            ZeroAll();

            List<Flake> flakes = engine.Flakes;
            for (int i = 0; i < flakes.Count; i++)
            {
                Flake f = flakes[i];
                double alpha = 0.30 + 0.60 * f.Depth;
                double glint = 0.5 + 0.5 * Math.Sin(f.Twinkle);
                alpha *= 0.84 + 0.32 * glint * f.Depth;
                DrawDisc(f.X, f.Y, f.R, (int)(SnowAlpha * alpha));
            }

            List<Particle> particles = engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                int alpha = (int)(SnowAlpha * 0.9 * p.Life);
                if (alpha > 0) DrawDisc(p.X, p.Y, p.R, alpha);
            }

            DrawSnow(engine);
            DrawLedgeCaps(engine);
        }

        private void ZeroAll()
        {
            Native.ZeroMemory(bits, new IntPtr((long)Width * Height * 4));
        }

        /// <summary>Packs a snow pixel with the given alpha.</summary>
        private static int SnowPixel(int alpha)
        {
            return unchecked((alpha << 24) | (SnowColorR << 16) | (SnowColorG << 8) | SnowColorB);
        }

        /// <summary>
        /// Draws one soft blob. The falloff matches the sprite the GPU renderer uses, so both
        /// paths look the same.
        /// </summary>
        private void DrawDisc(double cx, double cy, double r, int alpha)
        {
            if (r <= 0.05 || alpha <= 0) return;
            double outer = r;
            int x0 = (int)Math.Floor(cx - outer);
            int x1 = (int)Math.Ceiling(cx + outer);
            int y0 = (int)Math.Floor(cy - outer);
            int y1 = (int)Math.Ceiling(cy + outer);
            if (x1 < 0 || x0 >= Width || y1 < 0 || y0 >= Height) return;
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > Width - 1) x1 = Width - 1;
            if (y1 > Height - 1) y1 = Height - 1;

            int* buf = (int*)bits;
            double outerSq = outer * outer;
            for (int y = y0; y <= y1; y++)
            {
                int rowOff = y * Width;
                double dy = y + 0.5 - cy;
                double dySq = dy * dy;
                if (dySq > outerSq) continue;
                for (int x = x0; x <= x1; x++)
                {
                    double dx = x + 0.5 - cx;
                    double dSq = dx * dx + dySq;
                    if (dSq > outerSq) continue;
                    double t = Math.Sqrt(dSq) / outer;

                    // Solid core out to 45% of the radius, then a smooth fade to nothing.
                    double falloff;
                    if (t <= 0.45) falloff = 1.0;
                    else if (t >= 1.0) falloff = 0.0;
                    else
                    {
                        double s = (t - 0.45) / 0.55;
                        falloff = 1.0 - (s * s * (3.0 - 2.0 * s));
                    }

                    int a = (int)(alpha * falloff);
                    if (a <= 0) continue;
                    int off = rowOff + x;
                    int old = buf[off];
                    int inv = 255 - a;
                    int oa = (old >> 24) & 255;
                    int na = a + (oa * inv + 127) / 255;
                    if (na > 255) na = 255;
                    buf[off] = SnowPixel(na);
                }
            }
        }

        private void DrawSnow(SnowEngine engine)
        {
            double[] heights = engine.SnowHeight;
            int n = heights.Length;
            if (n < 2) return;

            SnowProfile.BuildPolyline(heights, 0, n - 1, 0, Height, Width, samplesX, samplesY);
            if (samplesX.Count < 2) return;

            // Interpolate the top boundary for every column.
            int k = 0;
            double maxTop = 0;
            for (int x = 0; x < Width; x++)
            {
                while (k < samplesX.Count - 2 && samplesX[k + 1] <= x) k++;
                double x0 = samplesX[k], x1 = samplesX[k + 1];
                double y0 = samplesY[k], y1 = samplesY[k + 1];
                double t = (x1 > x0) ? (x - x0) / (x1 - x0) : 0;
                double y = y0 + (y1 - y0) * t;
                if (y < 0) y = 0;
                if (y > Height) y = Height;
                top[x] = y;
                if (y > maxTop) maxTop = y;
            }

            int* buf = (int*)bits;

            // Every row below the lowest point of the surface is completely covered by snow;
            // rows above it are filled column by column so the wavy top edge is preserved.
            int flatStartRow = (int)Math.Ceiling(maxTop);
            if (flatStartRow < 0) flatStartRow = 0;
            if (flatStartRow > Height) flatStartRow = Height;

            // Wavy band: per-column fill until the flat region begins.
            for (int x = 0; x < Width; x++)
            {
                double y = top[x];
                int yTop = (int)Math.Floor(y);
                if (yTop < 0) yTop = 0;
                if (yTop > Height - 1) continue;

                double cov = yTop + 1 - y;
                if (cov > 1) cov = 1;
                if (cov > 0)
                {
                    int a = (int)(SnowAlpha * cov);
                    if (a > 0)
                    {
                        int off = yTop * Width + x;
                        int old = buf[off];
                        int inv = 255 - a;
                        int oa = (old >> 24) & 255;
                        int na = a + (oa * inv + 127) / 255;
                        if (na > 255) na = 255;
                        buf[off] = SnowPixel(na);
                    }
                }

                int startRow = yTop + 1;
                int endRow = flatStartRow; // exclusive: rows below this are filled row-wise
                if (endRow > Height) endRow = Height;
                int off2 = startRow * Width + x;
                for (int row = startRow; row < endRow; row++, off2 += Width)
                {
                    buf[off2] = SnowPixel(SnowAlpha);
                }
            }

            // Flat region rows.
            if (flatStartRow < Height)
            {
                int rowBytes = Width * 4;
                byte* p = (byte*)bits + (long)flatStartRow * Width * 4;
                int rowsLeft = Height - flatStartRow;
                long total = (long)rowsLeft * rowBytes;
                FillBytes((IntPtr)p, 0xE6, total);
            }
        }

        /// <summary>
        /// Draws the snow ridges on the window edges. Only the parts of an edge that no other
        /// window covers are painted.
        /// </summary>
        private void DrawLedgeCaps(SnowEngine engine)
        {
            List<LedgeView> ledges = engine.Ledges;
            for (int i = 0; i < ledges.Count; i++)
            {
                LedgeView view = ledges[i];
                if (view == null || view.Heights == null || view.Heights.Length < 2) continue;

                for (int s = 0; s < view.SpanCount; s++)
                {
                    double x0 = view.SpanLeft[s];
                    double x1 = view.SpanRight[s];
                    if (x1 - x0 < 0.5) continue;

                    int from = (int)Math.Floor((x0 - view.Left) / SnowEngine.SPACING);
                    int to = (int)Math.Ceiling((x1 - view.Left) / SnowEngine.SPACING);
                    if (from < 0) from = 0;
                    if (to > view.Heights.Length - 1) to = view.Heights.Length - 1;
                    if (to <= from) continue;

                    SnowProfile.BuildPolyline(view.Heights, from, to, view.Left, view.Top, x1, samplesX, samplesY);
                    if (samplesX.Count < 2) continue;

                    FillSpan(view, x0, x1);
                }
            }
        }

        /// <summary>Fills the columns of one visible piece of a window edge with snow.</summary>
        private void FillSpan(LedgeView view, double x0, double x1)
        {
            int* buf = (int*)bits;
            int count = samplesX.Count;
            int k = 0;
            int bottom = (int)Math.Round(view.Top + 4.0);
            if (bottom > Height) bottom = Height;

            int first = (int)Math.Ceiling(x0);
            int last = (int)Math.Floor(x1);
            for (int x = first; x <= last; x++)
            {
                if (x < 0 || x >= Width) continue;

                while (k < count - 2 && samplesX[k + 1] <= x) k++;
                double sx0 = samplesX[k], sx1 = samplesX[k + 1];
                double sy0 = samplesY[k], sy1 = samplesY[k + 1];
                double t = (sx1 > sx0) ? (x - sx0) / (sx1 - sx0) : 0;
                double y = sy0 + (sy1 - sy0) * t;
                if (y < 0) y = 0;

                int yTop = (int)Math.Floor(y);
                if (yTop < 0) yTop = 0;

                double cov = yTop + 1 - y;
                if (cov > 1) cov = 1;
                if (cov > 0)
                {
                    int a = (int)(SnowAlpha * cov);
                    if (a > 0)
                    {
                        int off = yTop * Width + x;
                        int old = buf[off];
                        int inv = 255 - a;
                        int oa = (old >> 24) & 255;
                        int na = a + (oa * inv + 127) / 255;
                        if (na > 255) na = 255;
                        buf[off] = SnowPixel(na);
                    }
                }

                int startRow = yTop + 1;
                int off2 = startRow * Width + x;
                for (int row = startRow; row < bottom; row++, off2 += Width)
                {
                    buf[off2] = SnowPixel(SnowAlpha);
                }
            }
        }

        private void FillBytes(IntPtr dest, int value, long count)
        {
            memset(dest, value, new IntPtr(count));
        }
    }
}

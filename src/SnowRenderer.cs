using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Software renderer for the transparent overlay bitmap (premultiplied BGRA, DIP resolution).
    /// Reproduces the original Canvas drawing: white circles with 0.9 alpha, landing particles,
    /// and the smoothed accumulation curve.
    /// </summary>
    public unsafe class SnowRenderer
    {
        public int Width;
        public int Height;
        private IntPtr bits;

        private double[] top;    // per-column snow surface y
        private double[] samplesX;
        private double[] samplesY;
        private int sampleCount;

        private const int SnowAlpha = 230; // 0.9 * 255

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
            int maxSamples = (int)(width / SnowEngine.SPACING) * 12 + 32;
            samplesX = new double[maxSamples];
            samplesY = new double[maxSamples];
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
                DrawDisc(f.X, f.Y, f.R, SnowAlpha);
            }

            List<Particle> particles = engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                int alpha = (int)(SnowAlpha * p.Life);
                if (alpha > 0) DrawDisc(p.X, p.Y, p.R, alpha);
            }

            DrawSnow(engine);
        }

        private void ZeroAll()
        {
            Native.ZeroMemory(bits, new IntPtr((long)Width * Height * 4));
        }

        private void DrawDisc(double cx, double cy, double r, int alpha)
        {
            if (r <= 0.05 || alpha <= 0) return;
            double outer = r + 0.5;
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
                    double cov = outer - Math.Sqrt(dSq);
                    if (cov > 1) cov = 1;
                    int a = (int)(alpha * cov);
                    if (a <= 0) continue;
                    int off = rowOff + x;
                    int old = buf[off];
                    int inv = 255 - a;
                    int oa = (old >> 24) & 255;
                    int na = a + (oa * inv + 127) / 255;
                    if (na > 255) na = 255;
                    buf[off] = (na << 24) | (na << 16) | (na << 8) | na;
                }
            }
        }

        private void BuildSnowPath(double[] heights)
        {
            int n = heights.Length;
            int si = 0;
            // moveTo(0, height); lineTo(0, height - h[0])
            samplesX[si] = 0; samplesY[si] = Height; si++;
            samplesX[si] = 0; samplesY[si] = Height - heights[0]; si++;

            const int steps = 10;
            for (int i = 1; i < n - 1; i++)
            {
                double x1 = i * SnowEngine.SPACING;
                double x2 = (i + 1) * SnowEngine.SPACING;
                double y1 = Height - heights[i];
                double y2 = Height - heights[i + 1];
                double startX = samplesX[si - 1];
                double startY = samplesY[si - 1];
                double cpx = x1, cpy = y1;
                double endx = (x1 + x2) / 2, endy = (y1 + y2) / 2;
                for (int s = 1; s <= steps; s++)
                {
                    double t = s / (double)steps;
                    double mt = 1 - t;
                    double px = mt * mt * startX + 2 * mt * t * cpx + t * t * endx;
                    double py = mt * mt * startY + 2 * mt * t * cpy + t * t * endy;
                    samplesX[si] = px; samplesY[si] = py; si++;
                }
            }
            samplesX[si] = Width; samplesY[si] = Height - heights[n - 1]; si++;
            samplesX[si] = Width; samplesY[si] = Height; si++;
            sampleCount = si;
        }

        private void DrawSnow(SnowEngine engine)
        {
            double[] heights = engine.SnowHeight;
            int n = heights.Length;
            if (n < 2) return;

            BuildSnowPath(heights);

            // Interpolate the top boundary for every column.
            int k = 0;
            double maxTop = 0;
            for (int x = 0; x < Width; x++)
            {
                while (k < sampleCount - 2 && samplesX[k + 1] <= x) k++;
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
                        buf[off] = (na << 24) | (na << 16) | (na << 8) | na;
                    }
                }

                int startRow = yTop + 1;
                int endRow = flatStartRow; // exclusive: rows below this are filled row-wise
                if (endRow > Height) endRow = Height;
                int off2 = startRow * Width + x;
                for (int row = startRow; row < endRow; row++, off2 += Width)
                {
                    buf[off2] = unchecked((int)0xE6E6E6E6);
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

        private void FillBytes(IntPtr dest, int value, long count)
        {
            memset(dest, value, new IntPtr(count));
        }
    }
}
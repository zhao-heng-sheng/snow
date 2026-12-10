using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Software renderer for the transparent overlay bitmap (premultiplied BGRA, DIP resolution).
    /// Mirrors the GPU painter: contact shadow, baseline-anchored depth gradient, rim highlight,
    /// deterministic glints and far/near flakes. Both paths read the same <see cref="SnowLook"/>
    /// table, so the fallback does not drift away from the GPU picture.
    /// </summary>
    public unsafe class SnowRenderer
    {
        public int Width;
        public int Height;
        private IntPtr bits;

        private double[] top;    // per-column snow surface y
        private readonly List<double> samplesX = new List<double>();
        private readonly List<double> samplesY = new List<double>();

        /// <summary>The colour of the snow: #EBF2FF, the same tint the GPU path uses.</summary>
        private const float SnowColorR = SnowLook.BodyR;
        private const float SnowColorG = SnowLook.BodyG;
        private const float SnowColorB = SnowLook.BodyB;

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

            DrawContactShadows(engine);
            DrawGroundSnow(engine);
            DrawLedgeCaps(engine);
            DrawGlints(engine);
            DrawWetFilm(engine);

            // Far flakes first, near flakes last: a near flake drifts in front of the snow pile.
            DrawFlakes(engine, false);
            DrawClumps(engine);
            DrawParticles(engine);
            DrawFlakes(engine, true);
        }

        private void ZeroAll()
        {
            FillBytes(bits, 0, (long)Width * Height * 4);
        }

        /// <summary>Composites one premultiplied source pixel over the destination pixel.</summary>
        private static void BlendPixel(int* buf, int off, int src)
        {
            int sa = (src >> 24) & 255;
            if (sa <= 0) return;
            if (sa >= 255)
            {
                buf[off] = src;
                return;
            }
            int dst = buf[off];
            int da = (dst >> 24) & 255;
            if (da == 0)
            {
                buf[off] = src;
                return;
            }
            int inv = 255 - sa;
            int sr = (src >> 16) & 255;
            int sg = (src >> 8) & 255;
            int sb = src & 255;
            int dr = (dst >> 16) & 255;
            int dg = (dst >> 8) & 255;
            int db = dst & 255;
            int orr = sr + dr * inv / 255;
            int og = sg + dg * inv / 255;
            int ob = sb + db * inv / 255;
            int oa = sa + da * inv / 255;
            buf[off] = (oa << 24) | (orr << 16) | (og << 8) | ob;
        }

        /// <summary>
        /// Draws one soft blob. The falloff matches the sprite the GPU renderer uses, so both
        /// paths look the same.
        /// </summary>
        private void DrawDisc(double cx, double cy, double r, double alpha)
        {
            DrawDiscColored(cx, cy, r, alpha, SnowColorR, SnowColorG, SnowColorB);
        }

        private void DrawDiscColored(double cx, double cy, double r, double alpha, float cr, float cg, float cb)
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

                    int src = SnowLook.PackPremultiplied(cr, cg, cb, alpha * falloff);
                    BlendPixel(buf, rowOff + x, src);
                }
            }
        }

        /// <summary>
        /// The soft dark band under a window ridge. Without it the snow reads as a sticker
        /// rather than something lying on the title bar.
        /// </summary>
        private void DrawContactShadows(SnowEngine engine)
        {
            List<LedgeView> ledges = engine.Ledges;
            int* buf = (int*)bits;
            for (int i = 0; i < ledges.Count; i++)
            {
                LedgeView view = ledges[i];
                if (view == null || view.Shown == null || view.SpanCount == 0) continue;
                bool any = false;
                for (int b = 0; b < view.Shown.Length; b++) { if (view.Shown[b] > 0.04) { any = true; break; } }
                if (!any) continue;

                for (int s = 0; s < view.SpanCount; s++)
                {
                    double x0 = view.SpanLeft[s];
                    double x1 = view.SpanRight[s];
                    if (x1 - x0 < 0.5) continue;
                    int first = (int)Math.Ceiling(x0);
                    int last = (int)Math.Floor(x1);
                    if (first < 0) first = 0;
                    if (last > Width - 1) last = Width - 1;
                    for (int x = first; x <= last; x++)
                    {
                        for (int row = 0; row < (int)SnowLook.ShadowDepth; row++)
                        {
                            int y = (int)view.Top + row;
                            if (y < 0 || y >= Height) continue;
                            double fade = 1.0 - row / SnowLook.ShadowDepth;
                            int src = SnowLook.PackPremultiplied(SnowLook.ShadowR, SnowLook.ShadowG, SnowLook.ShadowB, 0.26 * fade);
                            BlendPixel(buf, y * Width + x, src);
                        }
                    }
                }
            }
        }

        /// <summary>The snow that piled up on the bottom of the screen.</summary>
        private void DrawGroundSnow(SnowEngine engine)
        {
            double[] heights = engine.GroundVis;
            int n = heights.Length;
            if (n < 2) return;

            SnowProfile.BuildPolyline(heights, 0, n - 1, 0, Height, Width, samplesX, samplesY);
            if (samplesX.Count < 2) return;

            // Interpolate the surface for every column.
            int k = 0;
            double minTop = Height;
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
                if (y < minTop) minTop = y;
            }

            double limit = engine.GroundLimit;
            double depth = Math.Max(Height - minTop, 0.5 * limit);
            if (depth < 0.1) depth = 0.1;
            FillColumns(0, Width - 1, Height, Height, depth);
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
                if (view == null || view.Shown == null || view.Shown.Length < 2) continue;

                for (int s = 0; s < view.SpanCount; s++)
                {
                    double x0 = view.SpanLeft[s];
                    double x1 = view.SpanRight[s];
                    if (x1 - x0 < 0.5) continue;

                    int from = (int)Math.Floor((x0 - view.Left) / SnowEngine.SPACING);
                    int to = (int)Math.Ceiling((x1 - view.Left) / SnowEngine.SPACING);
                    if (from < 0) from = 0;
                    if (to > view.Shown.Length - 1) to = view.Shown.Length - 1;
                    if (to <= from) continue;

                    SnowProfile.BuildPolyline(view.Shown, from, to, view.Left, view.Top, x1, samplesX, samplesY);
                    if (samplesX.Count < 2) continue;

                    // Per-column surface y for this visible piece.
                    int count = samplesX.Count;
                    int p = 0;
                    int first = (int)Math.Ceiling(x0);
                    int last = (int)Math.Floor(x1);
                    if (first < 0) first = 0;
                    if (last > Width - 1) last = Width - 1;
                    // Only the ends that sit at the ridge itself fade out. Where the piece stops
                    // because another window covers it, the cut stays sharp and the neighbour's own
                    // cap hides the seam. The ends near the corners fade instead of ending on a
                    // 6 DIP step just outside the rounded frame.
                    double fade = Math.Min(24.0, (x1 - x0) * 0.25);
                    bool fadeL = fade > 0.5 && Math.Abs(x0 - view.Left) < 1.0;
                    bool fadeR = fade > 0.5 && Math.Abs(x1 - view.Right) < 1.0;
                    for (int x = first; x <= last; x++)
                    {
                        while (p < count - 2 && samplesX[p + 1] <= x) p++;
                        double sx0 = samplesX[p], sx1 = samplesX[p + 1];
                        double sy0 = samplesY[p], sy1 = samplesY[p + 1];
                        double t = (sx1 > sx0) ? (x - sx0) / (sx1 - sx0) : 0;
                        double y = sy0 + (sy1 - sy0) * t;
                        if (y < 0) y = 0;
                        if (fadeL || fadeR)
                        {
                            double d = double.MaxValue;
                            if (fadeL) d = x - x0;
                            if (fadeR && x1 - x < d) d = x1 - x;
                            if (d < fade)
                            {
                                double e = d / fade;
                                e = e * e * (3 - 2 * e);
                                y = view.Top - (view.Top - y) * e;
                            }
                        }
                        // A column whose snow has faded to nothing draws no skirt: otherwise the
                        // ridge would leave a hairline of white along the sill all the way to the
                        // window corner, which is exactly the edge the inset is meant to clear.
                        if (view.Top - y < 0.35)
                        {
                            top[x] = Height + 10.0;
                            continue;
                        }
                        top[x] = y;
                    }

                    double maxH = 0;
                    for (int b = from; b <= to; b++) { if (view.Shown[b] > maxH) maxH = view.Shown[b]; }
                    double depth = Math.Max(maxH, 0.5 * engine.MaxDepth);
                    if (depth < 0.1) depth = 0.1;
                    int bottom = (int)Math.Round(view.Top + SnowLook.CapSkirt);
                    if (bottom > Height) bottom = Height;
                    FillColumns(first, last, bottom, view.Top + SnowLook.CapSkirt, depth);
                }
            }
        }

        /// <summary>
        /// Fills the columns between the first and the last one down to <paramref name="bottom"/>
        /// with the body gradient and paints the rim / inner line on top.
        /// </summary>
        private void FillColumns(int first, int last, int bottom, double baseY, double depth)
        {
            int* buf = (int*)bits;
            double lutStep = SnowLook.BodyLutSteps / depth;
            if (first < 0) first = 0;
            if (last > Width - 1) last = Width - 1;
            if (bottom > Height) bottom = Height;

            for (int x = first; x <= last; x++)
            {
                double y = top[x];
                int yTop = (int)Math.Floor(y);
                if (yTop < 0) yTop = 0;
                if (yTop >= bottom) continue;

                double cov = yTop + 1 - y;
                if (cov > 1) cov = 1;
                if (cov < 0) cov = 0;

                // Body: baseline-anchored gradient, so thin snow is see-through and deep snow
                // is nearly solid.
                double pos = (baseY - (yTop + 0.5)) / depth * SnowLook.BodyLutSteps;
                if (pos < 0) pos = 0;
                if (pos > SnowLook.BodyLutSteps) pos = SnowLook.BodyLutSteps;

                int idx = (int)(pos + 0.5);
                float br, bg, bb, ba;
                SnowLook.SampleBody(idx / (double)SnowLook.BodyLutSteps, out br, out bg, out bb, out ba);
                BlendPixel(buf, yTop * Width + x, SnowLook.PackPremultiplied(br, bg, bb, ba * cov));

                int row = yTop + 1;
                while (row < bottom)
                {
                    idx = (int)(pos + 0.5);
                    BlendPixel(buf, row * Width + x, SnowLook.BodyLutIndex(idx));
                    pos -= lutStep;
                    row++;
                }

                // Rim highlight: a bright outer line with a soft halo under it, plus the
                // refracted inner line a little below the surface.
                BlendPixel(buf, yTop * Width + x,
                    SnowLook.PackPremultiplied(SnowLook.HiR, SnowLook.HiG, SnowLook.HiB, 0.92));
                int halo1 = yTop + 1;
                if (halo1 < bottom)
                {
                    BlendPixel(buf, halo1 * Width + x,
                        SnowLook.PackPremultiplied(SnowLook.HiR, SnowLook.HiG, SnowLook.HiB, 0.22));
                }
                int halo2 = yTop + 2;
                if (halo2 < bottom)
                {
                    BlendPixel(buf, halo2 * Width + x,
                        SnowLook.PackPremultiplied(SnowLook.HiR, SnowLook.HiG, SnowLook.HiB, 0.11));
                }
                int inner = (int)Math.Round(y + 1.7);
                if (inner >= 0 && inner < bottom)
                {
                    BlendPixel(buf, inner * Width + x,
                        SnowLook.PackPremultiplied(SnowLook.BodyR, SnowLook.BodyG, SnowLook.BodyB, 0.35));
                }
            }
        }

        /// <summary>Deterministic sparkles on the snow surface.</summary>
        private void DrawGlints(SnowEngine engine)
        {
            int* buf = (int*)bits;
            int drawn = DrawGlintsFor(buf, engine.GroundVis, 0x534E4F57, 0, Height, engine.Time, 0);
            List<LedgeView> ledges = engine.Ledges;
            for (int i = 0; i < ledges.Count && drawn < 48; i++)
            {
                LedgeView view = ledges[i];
                if (view == null || view.Shown == null) continue;
                int key = view.Hwnd.ToInt32() ^ 0x5A5A;
                drawn = DrawGlintsFor(buf, view.Shown, key, view.Left, view.Top, engine.Time, drawn);
            }
        }

        private int DrawGlintsFor(int* buf, double[] heights, int key, double originX, double baseY,
                                  double time, int drawn)
        {
            if (heights == null) return drawn;
            for (int i = 0; i < heights.Length && drawn < 48; i++)
            {
                if (heights[i] < 2.5) continue;
                if (SnowLook.Hash01(key, i) >= 0.11) continue;
                double h1 = SnowLook.Hash01(key + 7, i);
                double h2 = SnowLook.Hash01(key + 13, i);
                double h3 = SnowLook.Hash01(key + 29, i);
                double radius = 1.8 + 2.0 * h1;
                double omega = 1.6 + 2.6 * h2;
                double phase = h3 * Math.PI * 2.0;
                double pulse = Math.Sin(omega * time + phase);
                if (pulse <= 0) continue;
                double alpha = 0.85 * Math.Pow(pulse, 6.0);
                if (alpha <= 0.02) continue;

                int cx = (int)Math.Round(originX + (i + 0.5) * SnowEngine.SPACING);
                int cy = (int)Math.Round(baseY - heights[i]);
                int arm = (int)Math.Round(radius);
                int centre = SnowLook.PackPremultiplied(SnowLook.HiR, SnowLook.HiG, SnowLook.HiB, alpha);
                for (int d = -arm; d <= arm; d++)
                {
                    double a = alpha * (1.0 - Math.Abs(d) / (double)(arm + 1));
                    int px = SnowLook.PackPremultiplied(SnowLook.HiR, SnowLook.HiG, SnowLook.HiB, a);
                    Plot(buf, cx + d, cy, px);
                    Plot(buf, cx, cy + d, px);
                }
                Plot(buf, cx, cy, centre);
                drawn++;
            }
            return drawn;
        }

        private void Plot(int* buf, int x, int y, int src)
        {
            if (x < 0 || y < 0 || x >= Width || y >= Height) return;
            BlendPixel(buf, y * Width + x, src);
        }

        /// <summary>Wet film: buckets the cursor just melted look darker for a few seconds.</summary>
        private void DrawWetFilm(SnowEngine engine)
        {
            int* buf = (int*)bits;
            int drawn = DrawWetFor(buf, engine.GroundVis, engine.GroundWet, 0, Height, 0);

            List<LedgeView> ledges = engine.Ledges;
            for (int i = 0; i < ledges.Count && drawn < 64; i++)
            {
                LedgeView view = ledges[i];
                if (view == null) continue;
                drawn = DrawWetFor(buf, view.Shown, view.Wet, view.Left, view.Top, drawn);
            }
        }

        private int DrawWetFor(int* buf, double[] vis, double[] wet, double originX, double baseY, int drawn)
        {
            if (vis == null || wet == null) return drawn;
            int n = Math.Min(vis.Length, wet.Length);
            for (int i = 0; i < n && drawn < 64; i++)
            {
                if (wet[i] <= 0.05) continue;
                double h = Math.Min(wet[i], 2.5);
                double alpha = Math.Min(0.5, wet[i] * 0.35);
                if (alpha <= 0.01) continue;
                int x = (int)Math.Round(originX + i * SnowEngine.SPACING);
                double surface = vis[i] > 0.02 ? vis[i] : 0.0;
                int y0 = (int)Math.Round(baseY - surface);
                int y1 = (int)Math.Round(baseY - vis[i] + h);
                if (y0 < 0) y0 = 0;
                if (y1 > Height) y1 = Height;
                int src = SnowLook.PackPremultiplied(SnowLook.WetR, SnowLook.WetG, SnowLook.WetB, alpha);
                for (int yy = y0; yy < y1; yy++)
                {
                    Plot(buf, x, yy, src);
                }
                drawn++;
            }
            return drawn;
        }

        /// <summary>Falling clumps of snow: a big soft ball plus a slightly offset small one.</summary>
        private void DrawClumps(SnowEngine engine)
        {
            List<Clump> clumps = engine.Clumps;
            for (int i = 0; i < clumps.Count; i++)
            {
                Clump c = clumps[i];
                if (c.R <= 0.1 || c.Hold > 0.5) continue;
                DrawDisc(c.X, c.Y, c.R, 0.95);
                DrawDisc(c.X + c.R * 0.35, c.Y - c.R * 0.2, c.R * 0.62, 0.8);
            }
        }

        private void DrawFlakes(SnowEngine engine, bool near)
        {
            List<Flake> flakes = engine.Flakes;
            for (int i = 0; i < flakes.Count; i++)
            {
                Flake f = flakes[i];
                if ((f.Depth > 0.6) != near) continue;
                double alpha = 0.38 + 0.55 * f.Depth;
                double glint = 0.5 + 0.5 * Math.Sin(f.Twinkle);
                alpha *= 0.84 + 0.32 * glint * f.Depth;
                DrawDisc(f.X, f.Y, f.R, alpha);
            }
        }

        private void DrawParticles(SnowEngine engine)
        {
            List<Particle> particles = engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                if (p.Life <= 0) continue;
                if (p.Kind == 1) DrawDiscColored(p.X, p.Y, p.R, 0.95 * p.Life, SnowLook.DropR, SnowLook.DropG, SnowLook.DropB);
                else DrawDisc(p.X, p.Y, p.R, 0.85 * p.Life);
            }
        }

        private void FillBytes(IntPtr dest, int value, long count)
        {
            memset(dest, value, new IntPtr(count));
        }
    }
}
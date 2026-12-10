using System;
using System.Collections.Generic;

namespace SnowEffect
{
    /// <summary>One quadratic Bezier segment of a snow outline (control point + end point).</summary>
    public struct QuadSeg
    {
        public float Cx, Cy;
        public float Ex, Ey;
    }

    /// <summary>
    /// Builds the smoothed silhouette of a snow surface.
    ///
    /// A height map is sampled every <see cref="SnowEngine.SPACING"/> units: heights[i] is the
    /// thickness of the snow at x = originX + i * SPACING, measured upwards from baseY.
    /// The curve runs through the midpoints between neighbouring samples, exactly like the
    /// original canvas implementation did, so the picture stays recognisable.
    ///
    /// The GPU painter and the offline preview share this code, therefore both draw the
    /// identical shape.
    /// </summary>
    public static class SnowProfile
    {
        /// <summary>
        /// Appends the smoothed top surface of the height map to <paramref name="segments"/>.
        /// The curve starts at sample <paramref name="from"/> and ends at (endX, baseY - heights[to]).
        /// </summary>
        public static void BuildSurface(double[] heights, int from, int to, double originX, double baseY,
                                        double endX, List<QuadSeg> segments)
        {
            if (heights == null || segments == null) return;
            if (from < 0) from = 0;
            if (to >= heights.Length) to = heights.Length - 1;
            if (to < from) return;

            double spacing = SnowEngine.SPACING;

            for (int i = from + 1; i < to; i++)
            {
                double controlX = originX + i * spacing;
                double controlY = baseY - heights[i];
                double nextX = originX + (i + 1) * spacing;
                double nextY = baseY - heights[i + 1];

                QuadSeg seg;
                seg.Cx = (float)controlX;
                seg.Cy = (float)controlY;
                seg.Ex = (float)((controlX + nextX) * 0.5);
                seg.Ey = (float)((controlY + nextY) * 0.5);
                segments.Add(seg);
            }
        }

        /// <summary>
        /// Appends the smoothed surface between two arbitrary x positions.
        ///
        /// A window edge is often only partially visible: another window may cover its middle.
        /// The snow ridge then has to be drawn as several separate pieces, and each piece has to
        /// start and end exactly on the visible border instead of on a bucket boundary.
        /// </summary>
        public static void BuildSpanSurface(double[] heights, double originX, double baseY,
                                            double x0, double x1, List<QuadSeg> segments)
        {
            if (heights == null || segments == null) return;
            if (heights.Length == 0 || x1 <= x0) return;

            double spacing = SnowEngine.SPACING;
            double h0 = HeightAt(heights, originX, x0);
            double h1 = HeightAt(heights, originX, x1);

            int i0 = (int)Math.Floor((x0 - originX) / spacing);
            int i1 = (int)Math.Ceiling((x1 - originX) / spacing);
            if (i0 < 0) i0 = 0;
            if (i1 > heights.Length - 1) i1 = heights.Length - 1;

            for (int i = i0 + 1; i < i1; i++)
            {
                double controlX = originX + i * spacing;
                double controlY = baseY - heights[i];
                double nextX = originX + (i + 1) * spacing;
                double nextY = baseY - heights[i + 1];

                QuadSeg seg;
                seg.Cx = (float)controlX;
                seg.Cy = (float)controlY;
                seg.Ex = (float)((controlX + nextX) * 0.5);
                seg.Ey = (float)((controlY + nextY) * 0.5);
                segments.Add(seg);
            }

            // The last piece closes the curve exactly on the requested end position, so a ridge
            // that is cut off by another window ends flush with that window's border.
            QuadSeg last;
            last.Cx = (float)(originX + i1 * spacing);
            last.Cy = (float)(baseY - heights[i1]);
            last.Ex = (float)x1;
            last.Ey = (float)(baseY - h1);
            segments.Add(last);
        }

        /// <summary>
        /// Height of the surface at an arbitrary x, interpolated between the buckets. Used for
        /// the ends of a partially visible ledge.
        /// </summary>
        public static double HeightAt(double[] heights, double originX, double x)
        {
            if (heights == null || heights.Length == 0) return 0;
            double pos = (x - originX) / SnowEngine.SPACING;
            int i0 = (int)Math.Floor(pos);
            double frac = pos - i0;
            if (i0 < 0) return heights[0];
            if (i0 >= heights.Length - 1) return heights[heights.Length - 1];
            return heights[i0] + (heights[i0 + 1] - heights[i0]) * frac;
        }

        /// <summary>
        /// Samples the smoothed surface into a polyline. Used by the software renderer, which
        /// needs per-column surface positions.
        /// </summary>
        public static void BuildPolyline(double[] heights, int from, int to, double originX, double baseY,
                                         double endX, List<double> xs, List<double> ys)
        {
            if (heights == null) return;
            if (from < 0) from = 0;
            if (to >= heights.Length) to = heights.Length - 1;
            if (to < from) return;

            double spacing = SnowEngine.SPACING;
            xs.Clear();
            ys.Clear();

            double currentX = originX + from * spacing;
            double currentY = baseY - heights[from];
            xs.Add(currentX);
            ys.Add(currentY);

            const int steps = 6;
            for (int i = from + 1; i < to; i++)
            {
                double controlX = originX + i * spacing;
                double controlY = baseY - heights[i];
                double nextX = originX + (i + 1) * spacing;
                double nextY = baseY - heights[i + 1];
                double endXSeg = (controlX + nextX) * 0.5;
                double endYSeg = (controlY + nextY) * 0.5;

                for (int s = 1; s <= steps; s++)
                {
                    double t = s / (double)steps;
                    double mt = 1.0 - t;
                    xs.Add(mt * mt * currentX + 2 * mt * t * controlX + t * t * endXSeg);
                    ys.Add(mt * mt * currentY + 2 * mt * t * controlY + t * t * endYSeg);
                }
                currentX = endXSeg;
                currentY = endYSeg;
            }

            xs.Add(endX);
            ys.Add(baseY - heights[to]);
        }
    }

    /// <summary>
    /// Everything both painters and the physics have to agree on: the snow palette, the body
    /// gradient stops, the software renderer's depth table and the small kernels (deposit,
    /// melt, hash). Keeping these in one shared class is what stops the GPU picture and the
    /// CPU fallback from drifting apart.
    /// </summary>
    public static class SnowLook
    {
        // ---- geometry / timing budgets (see the v2.4 design document) ----
        public const double FrameDt = 1.0 / 60.0;

        /// <summary>Time constant of the display-height low pass (seconds).</summary>
        public const double VisTau = 0.09;

        /// <summary>
        /// Difference at which the display height snaps to the physical height (DIP).
        ///
        /// Only a real discontinuity (a window that was resized or replaced) should ever be
        /// this large: a whole ridge collapsing onto the ground rises in small steps now, so a
        /// smooth low pass can follow it. Snapping too early is what made a landing pile appear
        /// in one frame instead of swelling into place.
        /// </summary>
        public const double VisSnap = 24.0;

        /// <summary>
        /// Largest per-frame rise of the displayed height (DIP). Deposits are allowed to look
        /// continuous even when a whole clump lands in one frame.
        /// </summary>
        public const double VisRiseStep = 0.25;

        /// <summary>Largest per-frame drop of the displayed height (DIP); melting stays responsive.</summary>
        public const double VisFallStep = 1.2;

        /// <summary>Largest change of the per-frame rise (DIP/frame^2): keeps clump deposits smooth.</summary>
        public const double VisRiseAccel = 0.05;

        /// <summary>Largest change of the per-frame drop (DIP/frame^2).</summary>
        public const double VisFallAccel = 0.5;

        public const int ChunkBuckets = 64;
        public const double ChunkEpsilon = 0.12;
        public const int MaxChunksPerFrame = 4;

        /// <summary>Snow drawn below a window border so no gap shows through (DIP).</summary>
        public const double CapSkirt = 1.5;

        /// <summary>Height of the contact shadow below a ledge (DIP).</summary>
        public const double ShadowDepth = 5.0;

        // ---- palette (straight float RGB) ----
        public const float HiR = 1.00f, HiG = 1.00f, HiB = 1.00f;
        public const float BodyR = 0.92f, BodyG = 0.95f, BodyB = 1.00f;
        public const float MidR = 0.80f, MidG = 0.88f, MidB = 0.98f;
        public const float DeepR = 0.62f, DeepG = 0.74f, DeepB = 0.92f;
        public const float ShadowR = 0.05f, ShadowG = 0.08f, ShadowB = 0.14f;
        public const float WetR = 0.45f, WetG = 0.62f, WetB = 0.84f;
        public const float DropR = 0.62f, DropG = 0.80f, DropB = 0.96f;

        /// <summary>One gradient stop of the snow body gradient (straight alpha).</summary>
        public struct GradientStopData
        {
            public float Position;
            public float R, G, B, A;

            public GradientStopData(float position, float r, float g, float b, float a)
            {
                Position = position;
                R = r;
                G = g;
                B = b;
                A = a;
            }
        }

        private static readonly GradientStopData[] bodyStops = new GradientStopData[]
        {
            new GradientStopData(0.00f, DeepR, DeepG, DeepB, 0.46f),
            new GradientStopData(0.25f, MidR, MidG, MidB, 0.72f),
            new GradientStopData(0.60f, BodyR, BodyG, BodyB, 0.88f),
            new GradientStopData(1.00f, HiR, HiG, HiB, 0.95f)
        };

        private static readonly GradientStopData[] shadowStops = new GradientStopData[]
        {
            new GradientStopData(0.00f, ShadowR, ShadowG, ShadowB, 0.26f),
            new GradientStopData(1.00f, ShadowR, ShadowG, ShadowB, 0.00f)
        };

        public static GradientStopData[] BodyStops { get { return bodyStops; } }
        public static GradientStopData[] ShadowStops { get { return shadowStops; } }

        // ---- software-renderer depth table ----
        private const int LutCount = 64;
        private static readonly int[] bodyLut = BuildBodyLut();

        private static int[] BuildBodyLut()
        {
            int[] lut = new int[LutCount + 1];
            for (int i = 0; i <= LutCount; i++)
            {
                double t = i / (double)LutCount;
                float r, g, b, a;
                SampleBody(t, out r, out g, out b, out a);
                lut[i] = PackPremultiplied(r, g, b, a);
            }
            return lut;
        }

        /// <summary>Interpolates the body gradient at <paramref name="t"/> in [0,1].</summary>
        public static void SampleBody(double t, out float r, out float g, out float b, out float a)
        {
            if (t <= 0.0) { r = DeepR; g = DeepG; b = DeepB; a = 0.46f; return; }
            if (t >= 1.0) { r = HiR; g = HiG; b = HiB; a = 0.95f; return; }

            for (int i = 1; i < bodyStops.Length; i++)
            {
                if (t > bodyStops[i].Position) continue;
                GradientStopData s0 = bodyStops[i - 1];
                GradientStopData s1 = bodyStops[i];
                double span = s1.Position - s0.Position;
                double f = span <= 0 ? 0 : (t - s0.Position) / span;
                r = (float)(s0.R + (s1.R - s0.R) * f);
                g = (float)(s0.G + (s1.G - s0.G) * f);
                b = (float)(s0.B + (s1.B - s0.B) * f);
                a = (float)(s0.A + (s1.A - s0.A) * f);
                return;
            }
            r = HiR; g = HiG; b = HiB; a = 0.95f;
        }

        /// <summary>Premultiplied BGRA pixel (memory order B,G,R,A) for a straight-alpha colour.</summary>
        public static int PackPremultiplied(float r, float g, float b, double a)
        {
            int ai = (int)(a * 255.0 + 0.5);
            if (ai < 0) ai = 0;
            if (ai > 255) ai = 255;
            int ri = (int)(r * 255.0 * ai / 255.0 + 0.5);
            int gi = (int)(g * 255.0 * ai / 255.0 + 0.5);
            int bi = (int)(b * 255.0 * ai / 255.0 + 0.5);
            if (ri > 255) ri = 255;
            if (gi > 255) gi = 255;
            if (bi > 255) bi = 255;
            return (ai << 24) | (ri << 16) | (gi << 8) | bi;
        }

        /// <summary>Premultiplied pixel of the body gradient at a depth fraction in [0,1].</summary>
        public static int BodyLut(double depthFrac)
        {
            int i = (int)(depthFrac * LutCount + 0.5);
            return BodyLutIndex(i);
        }

        /// <summary>Premultiplied pixel of the body gradient at a pre-scaled LUT index.</summary>
        public static int BodyLutIndex(int index)
        {
            if (index < 0) index = 0;
            if (index > LutCount) index = LutCount;
            return bodyLut[index];
        }

        /// <summary>Number of steps in the body depth table.</summary>
        public const int BodyLutSteps = LutCount;

        // ---- deposition kernels ----

        /// <summary>Largest kernel half width the deposit helpers can ask for (buckets).</summary>
        public const int MaxDepositHalfWidth = 32;

        private static readonly double[] kernelSums = BuildKernelSums();

        private static double[] BuildKernelSums()
        {
            double[] sums = new double[MaxDepositHalfWidth + 1];
            for (int half = 0; half <= MaxDepositHalfWidth; half++)
            {
                sums[half] = KernelSum(half);
            }
            return sums;
        }

        private static double KernelSum(int halfWidth)
        {
            double sum = 0;
            for (int j = -halfWidth; j <= halfWidth; j++)
            {
                double u = j / (double)(halfWidth + 1);
                double w = 1 - u * u;
                sum += w * w;
            }
            return sum;
        }

        /// <summary>
        /// How wide a deposit should spread for a given amount of snow (bucket-height units).
        ///
        /// A single flake lands on the narrow kernel (a few buckets). A clump that has collected
        /// the snow of a whole window edge carries ten or a hundred times as much: spreading it
        /// over the same few buckets would raise a spike, which is exactly the "the bottom snow
        /// jumped up although almost nothing seemed to fall" report. Wider clumps therefore get a
        /// proportionally wider footprint.
        /// </summary>
        public static int DepositHalfWidth(double amount, int baseHalfWidth, int maxHalfWidth)
        {
            int extra = (int)(amount / 10.0);
            int half = baseHalfWidth + extra;
            if (half > maxHalfWidth) half = maxHalfWidth;
            if (half > MaxDepositHalfWidth) half = MaxDepositHalfWidth;
            return half;
        }

        /// <summary>
        /// Normalised deposition weight for bucket offset <paramref name="j"/>: a soft bump that
        /// spreads one landing over several buckets instead of making a one-bucket step.
        /// Ledge: halfWidth 2 (denominator 3); ground: halfWidth 4 (denominator 5).
        /// </summary>
        public static double DepositKernel(int j, int halfWidth)
        {
            if (j < -halfWidth || j > halfWidth) return 0;
            if (halfWidth > MaxDepositHalfWidth) halfWidth = MaxDepositHalfWidth;
            double u = j / (double)(halfWidth + 1);
            double w = 1 - u * u;
            return (w * w) / kernelSums[halfWidth];
        }

        // ---- rounded ridge ends ----

        /// <summary>
        /// Width (DIP) over which a window ridge is rounded off towards the window corner. The
        /// physical height map keeps its angle of repose, but the picture fades the last few
        /// buckets out with <see cref="EndEnvelope"/>: a ridge that ends on a hard wedge reads as
        /// a folded paper triangle, a shoulder that leaves the corner horizontally reads as snow.
        /// </summary>
        public const double CornerTaper = 28.0;

        /// <summary>
        /// Gap (DIP) kept clear at an end of a window edge whose rounded corner is on screen.
        /// Windows 11 rounds the top corners; snow that runs all the way to the edge hangs over
        /// the radius, above the glass, and reads as a plank laid across the corner. The gap is
        /// DIP, so it stays the same physical size on a scaled display.
        /// </summary>
        public const double CornerInset = 12.0;

        /// <summary>
        /// Pulls the ends of a window edge in by <see cref="CornerInset"/> where the window's
        /// rounded corner is on screen. An end that runs off the screen keeps its full extent:
        /// there is no corner to clear and the snow continues past the border. A very narrow
        /// window keeps its width, otherwise the inset would eat the whole ridge.
        /// </summary>
        public static void InsetCorners(ref double left, ref double right, bool cornerLeft, bool cornerRight)
        {
            if (right - left <= CornerInset * 4.0) return;
            if (cornerLeft) left += CornerInset;
            if (cornerRight) right -= CornerInset;
        }

        /// <summary>
        /// Run-out (DIP) of a ridge end whose peak is <paramref name="peak"/> DIP tall. A fixed
        /// taper draws a thin ridge and a thick ridge with the same bevel, which is what makes
        /// the end read as a cut plank; a drift ends where its own repose slope meets the sill,
        /// so the run scales with the height (about 2x, i.e. a 30 degree tail).
        /// </summary>
        public static double ShoulderRun(double peak)
        {
            double run = 2.0 * peak;
            if (run < 14.0) run = 14.0;
            // The 96 DIP ceiling is a floor for thin ridges, not a bevel for drifts that grew into
            // the depth slider's tall end: at 100% a 600 DIP wall ended on a 96 DIP cliff.
            double cap = peak > 48.0 ? 1.6 * peak : 96.0;
            if (run > cap) run = cap;
            return run;
        }

        /// <summary>
        /// Smooth 0..1 envelope for the end of a ridge: 0 at the window corner, 1 once
        /// <paramref name="taper"/> DIP away from it. The run is scaled to the local height by
        /// <see cref="ShoulderRun"/>, so a thin ridge and a thick one end with the same repose
        /// angle instead of the same bevel; the shape itself is a filled smoothstep, which leaves
        /// the corner and meets the drift with zero slope (no crease, no hanging lip).
        /// A non-positive taper disables the shaping (returns 1).
        /// </summary>
        public static double EndEnvelope(double distance, double taper)
        {
            if (taper <= 0.01) return 1.0;
            double u = distance / taper;
            if (u <= 0.0) return 0.0;
            if (u >= 1.0) return 1.0;
            double s = u * u * (3.0 - 2.0 * u);
            // ^0.85 fills the middle of the shoulder: the plain smoothstep leaves a long flat
            // tongue at the corner, this reads as a rounded lobe that still starts and ends level.
            return Math.Pow(s, 0.85);
        }

        /// <summary>Heat kernel of the melting cursor: (1 - u^2)^2 on |u| &lt;= 1.</summary>
        public static double MeltKernel(double u)
        {
            if (u <= -1.0 || u >= 1.0) return 0;
            double w = 1 - u * u;
            return w * w;
        }

        /// <summary>
        /// Horizontal reach of the cursor heat, as a multiple of the "融化范围" setting. A warm
        /// cursor melts a wide, shallow patch rather than a disc: the snow gives way along the
        /// sill before it does straight down the face.
        /// </summary>
        public const double MeltWidthFactor = 1.5;

        /// <summary>
        /// Vertical reach of the cursor heat, as a multiple of the setting. Together with
        /// <see cref="MeltWidthFactor"/> it makes the heated patch an ellipse that is half again
        /// as wide as it is tall.
        /// </summary>
        public const double MeltHeightFactor = 0.6;

        /// <summary>Deterministic 0..1 hash used for glint anchors and jitter.</summary>
        public static double Hash01(int a, int b)
        {
            unchecked
            {
                uint h = (uint)a * 0x9E3779B1u + (uint)b * 0x85EBCA77u;
                h ^= h >> 15;
                h *= 0xC2B2AE3Du;
                h ^= h >> 13;
                return (h & 0xFFFFFFu) / 16777215.0;
            }
        }

        public static double Clamp(double v, double min, double max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }
}

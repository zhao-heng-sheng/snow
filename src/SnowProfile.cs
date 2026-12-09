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
}

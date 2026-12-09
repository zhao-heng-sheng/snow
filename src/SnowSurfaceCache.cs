using System;
using System.Collections.Generic;
using SharpDX;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;

namespace SnowEffect
{
    /// <summary>
    /// How many geometries may be rebuilt in the current frame. Ground and every window ridge
    /// share one budget, so a ridge that changes quickly cannot starve the rest of the screen.
    /// </summary>
    public sealed class SnowChunkBudget
    {
        public int Remaining;
        public int Rebuilt;

        public SnowChunkBudget(int max)
        {
            Remaining = max < 0 ? 0 : max;
        }
    }

    /// <summary>
    /// Caches the silhouette of one snow surface as small chunks of Direct2D geometry.
    ///
    /// The geometry is built in a local coordinate system: x runs from the surface origin
    /// (a window's left edge, or 0 for the ground) and y runs up from the baseline. Moving a
    /// window therefore only changes the transform of the draw calls, never the geometry: a
    /// dragged window keeps its snow picture without a single rebuild.
    ///
    /// A chunk is rebuilt when one of its buckets moved by more than <see cref="SnowLook"/>
    /// .ChunkEpsilon, when its visible range changed, or when it was never built. Rebuilds are
    /// charged against <see cref="SnowChunkBudget"/> so the worst frame stays bounded.
    /// </summary>
    public sealed class SnowSurfaceCache : IDisposable
    {
        private sealed class Chunk
        {
            public double U0, U1;
            public int From, To;
            public double[] Snapshot;
            public D2D1.PathGeometry Body;
            public D2D1.PathGeometry Rim;
            public long BuiltStamp;
            public bool Dirty;
        }

        private readonly D2D1.Factory1 factory;
        private readonly List<Chunk> chunks = new List<Chunk>();
        private readonly List<QuadSeg> segments = new List<QuadSeg>();

        public double OriginX;
        public double BaseY;

        /// <summary>How far the snow body reaches below the baseline (DIP), so no gap shows through.</summary>
        public double Skirt;

        /// <summary>Depth the body gradient is scaled to (DIP); computed per surface, per frame.</summary>
        public double ReferenceDepth;

        /// <summary>Age of the oldest chunk that changed but could not be rebuilt (ms).</summary>
        public double MaxDirtyAgeMs;

        public int ChunkCount { get { return chunks.Count; } }

        /// <summary>Last measured rebuild / draw cost in ms (diagnostics).</summary>
        public double LastRebuildMs;
        public double LastDrawMs;

        private int rotate;

        public SnowSurfaceCache(D2D1.Factory1 factory)
        {
            this.factory = factory;
        }

        /// <summary>
        /// Brings the cached chunks in line with the current heights and visible spans, then
        /// spends the frame's rebuild budget on the chunks that are out of date.
        /// </summary>
        public void Sync(double[] heights, double[] spanLeft, double[] spanRight, int spanCount,
                         double originX, double baseY, double referenceDepth)
        {
            OriginX = originX;
            BaseY = baseY;
            ReferenceDepth = referenceDepth > 0.1 ? referenceDepth : 0.1;

            int n = heights == null ? 0 : heights.Length;
            if (n < 2 || spanLeft == null || spanRight == null || spanCount <= 0)
            {
                Clear();
                return;
            }

            double spacing = SnowEngine.SPACING;
            double maxU = (n - 1) * spacing;

            // Desired chunks: the visible spans split at bucket multiples of ChunkBuckets.
            int want = 0;
            for (int s = 0; s < spanCount; s++)
            {
                double a = spanLeft[s] - originX;
                double b = spanRight[s] - originX;
                if (a < 0) a = 0;
                if (b > maxU) b = maxU;
                if (b - a < 0.2) continue;
                int bucketFrom = (int)Math.Floor(a / spacing);
                int bucketTo = (int)Math.Ceiling(b / spacing);
                if (bucketFrom < 0) bucketFrom = 0;
                if (bucketTo > n - 1) bucketTo = n - 1;
                if (bucketTo <= bucketFrom) continue;

                int start = bucketFrom;
                while (start < bucketTo && want < 4096)
                {
                    int end = start + SnowLook.ChunkBuckets;
                    if (end > bucketTo) end = bucketTo;
                    double u0 = Math.Max(a, start * spacing);
                    double u1 = Math.Min(b, end * spacing);
                    if (u1 - u0 > 0.2) SetSpec(want++, u0, u1);
                    start = end;
                }
            }

            // Drop everything beyond the desired chunk count; replace mismatching chunks.
            for (int i = chunks.Count - 1; i >= want; i--)
            {
                DisposeChunk(chunks[i]);
                chunks.RemoveAt(i);
            }
            for (int i = 0; i < want; i++)
            {
                double u0, u1;
                GetSpec(i, out u0, out u1);
                if (i >= chunks.Count)
                {
                    Chunk fresh = new Chunk();
                    fresh.U0 = u0;
                    fresh.U1 = u1;
                    fresh.Dirty = true;
                    chunks.Add(fresh);
                    continue;
                }
                Chunk chunk = chunks[i];
                if (Math.Abs(chunk.U0 - u0) > 0.05 || Math.Abs(chunk.U1 - u1) > 0.05)
                {
                    DisposeChunk(chunk);
                    chunk.U0 = u0;
                    chunk.U1 = u1;
                    chunk.Snapshot = null;
                    chunk.Dirty = true;
                }
            }

            // Dirty = never built or a bucket moved by more than the epsilon.
            for (int i = 0; i < chunks.Count; i++)
            {
                Chunk chunk = chunks[i];
                if (chunk.Body == null || chunk.Snapshot == null)
                {
                    chunk.Dirty = true;
                    continue;
                }
                chunk.Dirty = SnapshotChanged(chunk, heights);
            }
        }

        private readonly List<double> specU0 = new List<double>();
        private readonly List<double> specU1 = new List<double>();

        private void SetSpec(int index, double u0, double u1)
        {
            while (specU0.Count <= index)
            {
                specU0.Add(0);
                specU1.Add(0);
            }
            specU0[index] = u0;
            specU1[index] = u1;
        }

        private void GetSpec(int index, out double u0, out double u1)
        {
            u0 = specU0[index];
            u1 = specU1[index];
        }

        private static bool SnapshotChanged(Chunk chunk, double[] heights)
        {
            if (chunk.Snapshot == null) return true;
            int count = chunk.To - chunk.From + 1;
            if (count <= 0 || chunk.Snapshot.Length != count) return true;
            if (chunk.To >= heights.Length) return true;
            for (int i = 0; i < count; i++)
            {
                if (Math.Abs(heights[chunk.From + i] - chunk.Snapshot[i]) > SnowLook.ChunkEpsilon) return true;
            }
            return false;
        }

        /// <summary>
        /// Rebuilds up to <paramref name="budget"/>.Remaining dirty chunks and reports the age of
        /// the oldest chunk that had to wait.
        /// </summary>
        public void Rebuild(double[] heights, SnowChunkBudget budget)
        {
            if (heights == null || heights.Length < 2) return;
            int count = chunks.Count;
            if (count == 0) { MaxDirtyAgeMs = 0; return; }

            long rebuildStart = System.Diagnostics.Stopwatch.GetTimestamp();
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double hz = System.Diagnostics.Stopwatch.Frequency / 1000.0;

            // Rotate the starting point so a permanently dirty chunk cannot be starved.
            int start = count > 0 ? rotate % count : 0;
            rotate = count > 0 ? (rotate + 1) % count : 0;

            for (int step = 0; step < count; step++)
            {
                int i = (start + step) % count;
                Chunk chunk = chunks[i];
                if (!chunk.Dirty) continue;
                if (budget != null && budget.Remaining <= 0) break;
                BuildChunk(chunk, heights);
                chunk.Dirty = false;
                chunk.BuiltStamp = now;
                if (budget != null)
                {
                    budget.Remaining--;
                    budget.Rebuilt++;
                }
            }

            double maxAge = 0;
            for (int i = 0; i < count; i++)
            {
                Chunk chunk = chunks[i];
                if (!chunk.Dirty) continue;
                double age = chunk.BuiltStamp == 0 ? 9999.0 : (now - chunk.BuiltStamp) / hz;
                if (age > maxAge) maxAge = age;
            }
            MaxDirtyAgeMs = maxAge;
            LastRebuildMs = (System.Diagnostics.Stopwatch.GetTimestamp() - rebuildStart) / (System.Diagnostics.Stopwatch.Frequency / 1000.0);
        }

        private void BuildChunk(Chunk chunk, double[] heights)
        {
            DisposeGeometry(chunk);

            int n = heights.Length;
            int from = (int)Math.Floor(chunk.U0 / SnowEngine.SPACING) - 1;
            int to = (int)Math.Ceiling(chunk.U1 / SnowEngine.SPACING) + 1;
            if (from < 0) from = 0;
            if (to > n - 1) to = n - 1;
            if (to < from) to = from;
            chunk.From = from;
            chunk.To = to;

            segments.Clear();
            SnowProfile.BuildSpanSurface(heights, 0, 0, chunk.U0, chunk.U1, segments);

            D2D1.PathGeometry body = new D2D1.PathGeometry(factory);
            using (D2D1.GeometrySink sink = body.Open())
            {
                double h0 = SnowProfile.HeightAt(heights, 0, chunk.U0);
                sink.BeginFigure(new Vector2((float)chunk.U0, (float)(-h0)), D2D1.FigureBegin.Filled);
                AddSegments(sink);
                sink.AddLine(new Vector2((float)chunk.U1, (float)Skirt));
                sink.AddLine(new Vector2((float)chunk.U0, (float)Skirt));
                sink.EndFigure(D2D1.FigureEnd.Closed);
                sink.Close();
            }
            chunk.Body = body;

            D2D1.PathGeometry rim = new D2D1.PathGeometry(factory);
            using (D2D1.GeometrySink sink = rim.Open())
            {
                double h0 = SnowProfile.HeightAt(heights, 0, chunk.U0);
                sink.BeginFigure(new Vector2((float)chunk.U0, (float)(-h0)), D2D1.FigureBegin.Hollow);
                AddSegments(sink);
                sink.EndFigure(D2D1.FigureEnd.Open);
                sink.Close();
            }
            chunk.Rim = rim;

            int count = to - from + 1;
            if (chunk.Snapshot == null || chunk.Snapshot.Length != count)
            {
                chunk.Snapshot = new double[count];
            }
            Array.Copy(heights, from, chunk.Snapshot, 0, count);
        }

        private void AddSegments(D2D1.GeometrySink sink)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                D2D1.QuadraticBezierSegment segment = new D2D1.QuadraticBezierSegment();
                segment.Point1 = new Vector2(segments[i].Cx, segments[i].Cy);
                segment.Point2 = new Vector2(segments[i].Ex, segments[i].Ey);
                sink.AddQuadraticBezier(segment);
            }
        }

        /// <summary>
        /// Draws every ready chunk: body gradient, outer rim, glow ring and the refracted inner
        /// line that sits a little below the surface.
        /// </summary>
        public void Draw(D2D1.DeviceContext ctx, D2D1.LinearGradientBrush bodyBrush,
                         D2D1.SolidColorBrush rimOuter, D2D1.SolidColorBrush rimGlow,
                         D2D1.SolidColorBrush rimInner)
        {
            long drawStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (ctx == null || chunks.Count == 0) return;

            if (bodyBrush != null)
            {
                bodyBrush.StartPoint = new RawVector2(0f, (float)Skirt);
                bodyBrush.EndPoint = new RawVector2(0f, (float)(Skirt - ReferenceDepth));
            }

            RawMatrix3x2 surface = new RawMatrix3x2(1f, 0f, 0f, 1f, (float)OriginX, (float)BaseY);
            ctx.Transform = surface;

            if (bodyBrush != null)
            {
                for (int i = 0; i < chunks.Count; i++)
                {
                    if (chunks[i].Body == null) continue;
                    ctx.FillGeometry(chunks[i].Body, bodyBrush);
                }
            }
            if (rimGlow != null)
            {
                for (int i = 0; i < chunks.Count; i++)
                {
                    if (chunks[i].Rim == null) continue;
                    ctx.DrawGeometry(chunks[i].Rim, rimGlow, 2.6f);
                }
            }
            if (rimOuter != null)
            {
                for (int i = 0; i < chunks.Count; i++)
                {
                    if (chunks[i].Rim == null) continue;
                    ctx.DrawGeometry(chunks[i].Rim, rimOuter, 1.1f);
                }
            }
            if (rimInner != null)
            {
                RawMatrix3x2 inner = new RawMatrix3x2(1f, 0f, 0f, 1f,
                    (float)OriginX, (float)(BaseY + 1.7));
                ctx.Transform = inner;
                for (int i = 0; i < chunks.Count; i++)
                {
                    if (chunks[i].Rim == null) continue;
                    ctx.DrawGeometry(chunks[i].Rim, rimInner, 1.0f);
                }
            }

            ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
            LastDrawMs = (System.Diagnostics.Stopwatch.GetTimestamp() - drawStart) / (System.Diagnostics.Stopwatch.Frequency / 1000.0);
        }

        public void Clear()
        {
            for (int i = 0; i < chunks.Count; i++) DisposeChunk(chunks[i]);
            chunks.Clear();
            MaxDirtyAgeMs = 0;
        }

        private static void DisposeGeometry(Chunk chunk)
        {
            if (chunk.Body != null) { chunk.Body.Dispose(); chunk.Body = null; }
            if (chunk.Rim != null) { chunk.Rim.Dispose(); chunk.Rim = null; }
        }

        private static void DisposeChunk(Chunk chunk)
        {
            DisposeGeometry(chunk);
            chunk.Snapshot = null;
        }

        /// <summary>Short diagnostic string for the debug log.</summary>
        public string Describe()
        {
            int dirty = 0;
            int never = 0;
            for (int i = 0; i < chunks.Count; i++)
            {
                if (chunks[i].Dirty) dirty++;
                if (chunks[i].BuiltStamp == 0) never++;
            }
            return "chunks=" + chunks.Count + " dirty=" + dirty + " never=" + never;
        }

        public void Dispose()
        {
            Clear();
        }
    }
}
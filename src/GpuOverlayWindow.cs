using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GdiRectangle = System.Drawing.Rectangle;
using SharpDX;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;
using DComp = SharpDX.DirectComposition;
using DXGI = SharpDX.DXGI;

namespace SnowEffect
{
    /// <summary>
    /// GPU-rendered monitor overlay: a click-through, always-on-top composition surface.
    /// The Direct2D target is allocated at the monitor's DIP resolution and the composition
    /// visual scales it to physical pixels, which keeps the picture identical to the original
    /// Canvas output while the CPU only submits draw calls.
    ///
    /// Every overlay owns the snow that sits on the window edges of its own monitor. Sharing
    /// one pile between monitors would mix up the bucket spacing of screens with a different
    /// DPI, so the state lives here, next to the renderer that draws it.
    /// </summary>
    public sealed class GpuOverlayWindow : IOverlay, IDisposable
    {
        private readonly GpuContext gpu;
        private readonly GdiRectangle bounds;
        private readonly double scale;
        private readonly int dipWidth;
        private readonly int dipHeight;
        private readonly IntPtr hwnd;
        private readonly DXGI.SwapChain1 swapChain;
        private readonly D2D1.Bitmap1 target;
        private readonly DComp.Target compositionTarget;
        private readonly DComp.Visual visual;
        private bool disposed;

        private readonly WindowTracker tracker;

        /// <summary>Cached geometry of one snow ridge, so it is not rebuilt every frame.</summary>
        private sealed class CapCache
        {
            public D2D1.PathGeometry Geometry;
            public double[] Heights;
            public double Left, Right, Top;
            public int SpanCount;
            public double[] SpanLeft = new double[0];
            public double[] SpanRight = new double[0];
            public int BuiltAt;
        }

        private readonly LedgeManager ledgeManager;
        private readonly Dictionary<IntPtr, CapCache> caps = new Dictionary<IntPtr, CapCache>();
        private readonly List<QuadSeg> segmentScratch = new List<QuadSeg>();

        private D2D1.Bitmap1 flakeSprite;
        private D2D1.PathGeometry groundGeometry;
        private double[] groundSnapshot;
        private int groundBuiltAt;

        private int renderCount;
        private double simMs;
        private double renderMs;
        private double groundRebuildMs;
        private int groundRebuildCount;

        /// <summary>How much a bucket has to change before the ground is redrawn (DIP).</summary>
        private const double GroundEpsilon = 0.35;

        /// <summary>How much a bucket has to change before a snow ridge is redrawn (DIP).</summary>
        private const double CapEpsilon = 0.2;

        /// <summary>Smallest gap between two rebuilds of the same shape (ms).</summary>
        private const int RebuildIntervalMs = 200;

        /// <summary>Snow drawn below the window border, so no gap shows through (DIP).</summary>
        private const double CapSkirt = 4.0;

        public SnowEngine Engine;

        public GdiRectangle Bounds { get { return bounds; } }
        public double Scale { get { return scale; } }

        public GpuOverlayWindow(GpuContext gpu, WindowTracker tracker, GdiRectangle physicalBounds, uint dpi, uint systemDpi, SnowSettings settings, int seed)
        {
            this.gpu = gpu;
            this.tracker = tracker;
            bounds = physicalBounds;
            scale = dpi / 96.0;
            if (scale < 1) scale = 1;
            dipWidth = Math.Max(1, (int)Math.Round(physicalBounds.Width / scale));
            dipHeight = Math.Max(1, (int)Math.Round(physicalBounds.Height / scale));

            int exStyle = Native.WS_EX_LAYERED | Native.WS_EX_NOREDIRECTIONBITMAP | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST |
                          Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            hwnd = Native.CreateWindowEx(exStyle, (IntPtr)OverlayWindowClass.Atom, IntPtr.Zero, Native.WS_POPUP,
                physicalBounds.X, physicalBounds.Y, physicalBounds.Width, physicalBounds.Height,
                IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateWindowEx failed: " + Marshal.GetLastWin32Error());
            }

            swapChain = gpu.CreateSwapChain(dipWidth, dipHeight);
            target = gpu.CreateTargetBitmap(swapChain);

            visual = gpu.CreateVisual();
            visual.Content = swapChain;
            RawMatrix3x2 transform = new RawMatrix3x2((float)scale, 0, 0, (float)scale, 0, 0);
            visual.SetTransform(ref transform);
            compositionTarget = gpu.CreateTarget(hwnd);
            compositionTarget.Root = visual;
            gpu.Commit();

            CreateFlakeSprite();

            Engine = new SnowEngine(dipWidth, dipHeight, settings, seed);
            ledgeManager = new LedgeManager(tracker, Engine, physicalBounds, scale);
            DebugLog.Write("gpu overlay hwnd=" + hwnd + " bounds=" + physicalBounds + " dpi=" + dpi +
                " scale=" + scale + " target=" + dipWidth + "x" + dipHeight +
                " exstyle=0x" + Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE).ToString("X8"));

            Render();
            Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
            Native.SetWindowPos(hwnd, new IntPtr(Native.HWND_TOPMOST), 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        public void Update(double cursorX, double cursorY)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            ledgeManager.Sync();
            double localX = (cursorX - bounds.X) / scale;
            double localY = (cursorY - bounds.Y) / scale;
            Engine.OnMouse(localX, localY);
            Engine.Update();
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            Render();
            long t2 = System.Diagnostics.Stopwatch.GetTimestamp();

            double hz = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            simMs = (t1 - t0) / hz;
            renderMs = (t2 - t1) / hz;
        }

        // ---------------------------------------------------------------------
        // Rendering
        // ---------------------------------------------------------------------

        private void Render()
        {
            D2D1.DeviceContext ctx = gpu.Context;
            renderCount++;
            ctx.Target = target;
            ctx.BeginDraw();
            ctx.Clear(null);
            if (Environment.GetEnvironmentVariable("SNOW_TEST_RECT") == "1")
            {
                D2D1.SolidColorBrush dbg = gpu.Brush;
                dbg.Opacity = 0.85f;
                ctx.FillRectangle(new RawRectangleF(0, 0, dipWidth, dipHeight), dbg);
                dbg.Opacity = 1f;
                ctx.FillRectangle(new RawRectangleF(0, 0, 40, 40), dbg);
                dbg.Opacity = 0.9f;
                ctx.EndDraw();
                swapChain.Present(0, DXGI.PresentFlags.None);
                return;
            }

            D2D1.SolidColorBrush brush = gpu.Brush;
            brush.Opacity = 0.9f;

            DrawFlakes(ctx);
            DrawParticles(ctx);
            DrawGround(ctx, brush);
            DrawWindowCaps(ctx, brush);

            ctx.EndDraw();
            if (renderCount % 120 == 0)
            {
                int withSnow = 0;
                double maxCap = 0;
                foreach (KeyValuePair<IntPtr, LedgeManager.LedgeState> pair in ledgeManager.Ledges)
                {
                    double[] hh = pair.Value.View.Heights;
                    if (hh == null) continue;
                    bool any = false;
                    for (int b = 0; b < hh.Length; b++)
                    {
                        if (hh[b] > 0.1) { any = true; if (hh[b] > maxCap) maxCap = hh[b]; }
                    }
                    if (any) withSnow++;
                }
                DebugLog.Write("caps ledges=" + ledgeManager.Ledges.Count + " withSnow=" + withSnow +
                    " maxCap=" + maxCap.ToString("F2") +
                    " simMs=" + simMs.ToString("F2") + " renderMs=" + renderMs.ToString("F2") +
                    " groundRebuild=" + groundRebuildCount + "/" + groundRebuildMs.ToString("F2") + "ms");            }
            swapChain.Present(0, DXGI.PresentFlags.None);
        }

        /// <summary>
        /// Draws the snowflakes as soft round blobs. A single pre-rendered sprite is scaled to
        /// the size of the flake, which is both prettier than a hard ellipse and cheaper than
        /// drawing a halo and a core separately.
        /// </summary>
        private void DrawFlakes(D2D1.DeviceContext ctx)
        {
            if (flakeSprite == null) return;
            List<Flake> flakes = Engine.Flakes;
            for (int i = 0; i < flakes.Count; i++)
            {
                Flake f = flakes[i];
                if (f.R <= 0.05) continue;

                // Far flakes are dimmer and smaller, near ones are brighter: that is what
                // turns a flat sheet of dots into a field with depth. The floor is high enough
                // that a distant flake is still visible on a light background.
                float alpha = (float)(0.38 + 0.55 * f.Depth);
                float glint = (float)(0.5 + 0.5 * Math.Sin(f.Twinkle));
                alpha *= 0.84f + 0.32f * glint * (float)f.Depth;
                if (alpha <= 0.02f) continue;

                float r = (float)f.R;
                // RawRectangleF is a Win32 RECT: left, top, right, bottom. Passing the size
                // instead of the far corner would stretch every flake across the screen.
                ctx.DrawBitmap(flakeSprite,
                    new RawRectangleF((float)f.X - r, (float)f.Y - r, (float)f.X + r, (float)f.Y + r),
                    alpha, D2D1.BitmapInterpolationMode.Linear);
            }
        }

        private void DrawParticles(D2D1.DeviceContext ctx)
        {
            if (flakeSprite == null) return;
            List<Particle> particles = Engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                if (p.R <= 0.05 || p.Life <= 0) continue;
                float alpha = (float)(0.85 * p.Life);
                if (alpha <= 0.02f) continue;
                float r = (float)p.R;
                ctx.DrawBitmap(flakeSprite,
                    new RawRectangleF((float)p.X - r, (float)p.Y - r, (float)p.X + r, (float)p.Y + r),
                    alpha, D2D1.BitmapInterpolationMode.Linear);
            }
        }

        /// <summary>The snow that piled up on the bottom of the screen.</summary>
        private void DrawGround(D2D1.DeviceContext ctx, D2D1.SolidColorBrush brush)
        {
            double[] heights = Engine.SnowHeight;
            int n = heights.Length;
            if (n < 2) return;

            bool rebuild = groundGeometry == null || groundSnapshot == null || groundSnapshot.Length != n;
            if (!rebuild)
            {
                for (int i = 0; i < n; i++)
                {
                    if (Math.Abs(heights[i] - groundSnapshot[i]) > GroundEpsilon)
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            // Rebuilding a geometry is the expensive part of a frame, so it is rate limited.
            int now = Environment.TickCount;
            if (rebuild && now - groundBuiltAt < RebuildIntervalMs) rebuild = false;

            if (rebuild)
            {
                long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
                if (groundGeometry != null)
                {
                    groundGeometry.Dispose();
                    groundGeometry = null;
                }

                segmentScratch.Clear();
                SnowProfile.BuildSurface(heights, 0, n - 1, 0, dipHeight, dipWidth, segmentScratch);

                D2D1.PathGeometry geometry = new D2D1.PathGeometry(gpu.D2dFactory);
                using (D2D1.GeometrySink sink = geometry.Open())
                {
                    sink.BeginFigure(new Vector2(0f, dipHeight), D2D1.FigureBegin.Filled);
                    sink.AddLine(new Vector2(0f, (float)(dipHeight - heights[0])));
                    for (int i = 0; i < segmentScratch.Count; i++)
                    {
                        D2D1.QuadraticBezierSegment segment = new D2D1.QuadraticBezierSegment();
                        segment.Point1 = new Vector2(segmentScratch[i].Cx, segmentScratch[i].Cy);
                        segment.Point2 = new Vector2(segmentScratch[i].Ex, segmentScratch[i].Ey);
                        sink.AddQuadraticBezier(segment);
                    }
                    sink.AddLine(new Vector2(dipWidth, (float)(dipHeight - heights[n - 1])));
                    sink.AddLine(new Vector2(dipWidth, dipHeight));
                    sink.EndFigure(D2D1.FigureEnd.Closed);
                    sink.Close();
                }
                groundGeometry = geometry;

                if (groundSnapshot == null || groundSnapshot.Length != n) groundSnapshot = new double[n];
                Array.Copy(heights, groundSnapshot, n);
                groundBuiltAt = now;

                long r1 = System.Diagnostics.Stopwatch.GetTimestamp();
                groundRebuildMs += (r1 - r0) / (System.Diagnostics.Stopwatch.Frequency / 1000.0);
                groundRebuildCount++;
            }

            ctx.FillGeometry(groundGeometry, brush);
        }

        /// <summary>
        /// The snow ridges that sit on the top edges of the visible windows. Every ridge is
        /// drawn only on the parts of the edge that are not covered by another window.
        /// </summary>
        private void DrawWindowCaps(D2D1.DeviceContext ctx, D2D1.SolidColorBrush brush)
        {
            DropStaleCaps();
            if (ledgeManager.Ledges.Count == 0) return;
            int now = Environment.TickCount;

            foreach (KeyValuePair<IntPtr, LedgeManager.LedgeState> pair in ledgeManager.Ledges)
            {
                LedgeView view = pair.Value.View;
                double[] heights = view.Heights;
                if (heights == null || heights.Length < 2 || view.SpanCount == 0)
                {
                    DropCap(pair.Key);
                    continue;
                }

                bool any = false;
                for (int b = 0; b < heights.Length; b++)
                {
                    if (heights[b] > 0.04) { any = true; break; }
                }
                if (!any)
                {
                    DropCap(pair.Key);
                    continue;
                }

                CapCache cache;
                if (!caps.TryGetValue(pair.Key, out cache))
                {
                    cache = new CapCache();
                    caps[pair.Key] = cache;
                }

                bool rebuild = cache.Geometry == null
                    || cache.Heights == null || cache.Heights.Length != heights.Length
                    || Math.Abs(cache.Left - view.Left) > 0.5
                    || Math.Abs(cache.Right - view.Right) > 0.5
                    || Math.Abs(cache.Top - view.Top) > 0.5
                    || cache.SpanCount != view.SpanCount
                    || !SpansMatch(cache, view)
                    || HeightsChanged(cache.Heights, heights, CapEpsilon);

                if (rebuild && now - cache.BuiltAt < RebuildIntervalMs) rebuild = false;

                if (rebuild)
                {
                    BuildCap(cache, view, heights);
                    cache.BuiltAt = now;
                }

                if (cache.Geometry != null) ctx.FillGeometry(cache.Geometry, brush);
            }
        }

        private static bool HeightsChanged(double[] cached, double[] current, double epsilon)
        {
            if (cached == null || cached.Length != current.Length) return true;
            for (int i = 0; i < current.Length; i++)
            {
                if (Math.Abs(cached[i] - current[i]) > epsilon) return true;
            }
            return false;
        }

        private static bool SpansMatch(CapCache cache, LedgeView view)
        {
            if (cache.SpanLeft.Length < view.SpanCount) return false;
            for (int i = 0; i < view.SpanCount; i++)
            {
                if (Math.Abs(cache.SpanLeft[i] - view.SpanLeft[i]) > 0.5) return false;
                if (Math.Abs(cache.SpanRight[i] - view.SpanRight[i]) > 0.5) return false;
            }
            return true;
        }

        private void BuildCap(CapCache cache, LedgeView view, double[] heights)
        {
            if (cache.Geometry != null)
            {
                cache.Geometry.Dispose();
                cache.Geometry = null;
            }

            D2D1.PathGeometry geometry = new D2D1.PathGeometry(gpu.D2dFactory);
            using (D2D1.GeometrySink sink = geometry.Open())
            {
                for (int s = 0; s < view.SpanCount; s++)
                {
                    double x0 = view.SpanLeft[s];
                    double x1 = view.SpanRight[s];
                    if (x1 - x0 < 0.5) continue;

                    double h0 = SnowProfile.HeightAt(heights, view.Left, x0);
                    double h1 = SnowProfile.HeightAt(heights, view.Left, x1);

                    segmentScratch.Clear();
                    SnowProfile.BuildSpanSurface(heights, view.Left, view.Top, x0, x1, segmentScratch);

                    sink.BeginFigure(new Vector2((float)x0, (float)(view.Top + CapSkirt)), D2D1.FigureBegin.Filled);
                    sink.AddLine(new Vector2((float)x0, (float)(view.Top - h0)));
                    for (int i = 0; i < segmentScratch.Count; i++)
                    {
                        D2D1.QuadraticBezierSegment segment = new D2D1.QuadraticBezierSegment();
                        segment.Point1 = new Vector2(segmentScratch[i].Cx, segmentScratch[i].Cy);
                        segment.Point2 = new Vector2(segmentScratch[i].Ex, segmentScratch[i].Ey);
                        sink.AddQuadraticBezier(segment);
                    }
                    sink.AddLine(new Vector2((float)x1, (float)(view.Top - h1)));
                    sink.AddLine(new Vector2((float)x1, (float)(view.Top + CapSkirt)));
                    sink.EndFigure(D2D1.FigureEnd.Closed);
                }
                sink.Close();
            }

            cache.Geometry = geometry;
            cache.Heights = (double[])heights.Clone();
            cache.Left = view.Left;
            cache.Right = view.Right;
            cache.Top = view.Top;
            cache.SpanCount = view.SpanCount;
            if (cache.SpanLeft.Length < view.SpanCount)
            {
                cache.SpanLeft = new double[view.SpanCount];
                cache.SpanRight = new double[view.SpanCount];
            }
            for (int i = 0; i < view.SpanCount; i++)
            {
                cache.SpanLeft[i] = view.SpanLeft[i];
                cache.SpanRight[i] = view.SpanRight[i];
            }
        }

        private void DropCap(IntPtr hwnd)
        {
            CapCache cache;
            if (!caps.TryGetValue(hwnd, out cache)) return;
            if (cache.Geometry != null) cache.Geometry.Dispose();
            caps.Remove(hwnd);
        }

        /// <summary>Frees the geometry of windows that are not on this screen any more.</summary>
        private void DropStaleCaps()
        {
            if (caps.Count == 0) return;
            List<IntPtr> stale = null;
            foreach (KeyValuePair<IntPtr, CapCache> pair in caps)
            {
                if (ledgeManager.Ledges.ContainsKey(pair.Key)) continue;
                if (stale == null) stale = new List<IntPtr>();
                stale.Add(pair.Key);
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++) DropCap(stale[i]);
        }

        /// <summary>
        /// Builds the sprite every snowflake is drawn with: a soft blob with a solid core and
        /// a feathered edge. The pixels are generated here, so the falloff is exactly what the
        /// physics asks for and no gradient brush is needed.
        /// </summary>
        private void CreateFlakeSprite()
        {
            const int size = 64;
            try
            {
                byte[] pixels = new byte[size * size * 4];
                double center = size / 2.0;
                double radius = size / 2.0;
                byte r = (byte)(GpuContext.SnowColorR * 255.0);
                byte g = (byte)(GpuContext.SnowColorG * 255.0);
                byte b = (byte)(GpuContext.SnowColorB * 255.0);

                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        double dx = x + 0.5 - center;
                        double dy = y + 0.5 - center;
                        double t = Math.Sqrt(dx * dx + dy * dy) / radius;

                        // Solid core out to 45% of the radius, then a smooth fade to nothing.
                        // A plain gaussian would make the flake look smaller and dimmer than
                        // the radius the physics asks for.
                        double alpha;
                        if (t <= 0.45) alpha = 1.0;
                        else if (t >= 1.0) alpha = 0.0;
                        else
                        {
                            double s = (t - 0.45) / 0.55;
                            alpha = 1.0 - (s * s * (3.0 - 2.0 * s));
                        }

                        int a = (int)(alpha * 255.0 + 0.5);
                        if (a < 0) a = 0;
                        if (a > 255) a = 255;
                        int off = (y * size + x) * 4;
                        // The bitmap is premultiplied, so the colour has to be scaled by the
                        // alpha as well. Without this the feathered edge is read as a fully
                        // opaque white rim instead of a soft fade.
                        pixels[off] = (byte)(b * alpha);      // B
                        pixels[off + 1] = (byte)(g * alpha);  // G
                        pixels[off + 2] = (byte)(r * alpha);  // R
                        pixels[off + 3] = (byte)a;            // A
                    }
                }

                D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
                props.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
                props.DpiX = 96;
                props.DpiY = 96;
                props.BitmapOptions = D2D1.BitmapOptions.None;

                using (DataStream stream = new DataStream(pixels.Length, true, true))
                {
                    stream.Write(pixels, 0, pixels.Length);
                    stream.Seek(0, System.IO.SeekOrigin.Begin);
                    flakeSprite = new D2D1.Bitmap1(gpu.Context, new Size2(size, size), stream, size * 4, props);
                }
                DebugLog.Write("flake sprite created " + size + "x" + size);
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("flake sprite failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        public void ApplySettings(SnowSettings settings)
        {
            Engine.ApplySettings(settings);
        }

        public void Close()
        {
            if (hwnd != IntPtr.Zero) Native.ShowWindow(hwnd, 0);
            Dispose();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (target != null) target.Dispose();
                if (swapChain != null) swapChain.Dispose();
                if (visual != null) visual.Dispose();
                if (flakeSprite != null) flakeSprite.Dispose();
                if (groundGeometry != null) groundGeometry.Dispose();
                foreach (CapCache cap in caps.Values) { if (cap.Geometry != null) cap.Geometry.Dispose(); }
                caps.Clear();
                if (compositionTarget != null) compositionTarget.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}

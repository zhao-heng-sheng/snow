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
    /// The snow body is not one flat colour any more: a baseline-anchored gradient makes thin
    /// snow see-through and deep snow solid, a contact shadow separates a ridge from the window
    /// it sits on, two rim strokes plus a refracted inner line catch the light, and deterministic
    /// glints twinkle on the surface.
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

        private readonly LedgeManager ledgeManager;
        private readonly Dictionary<IntPtr, SnowSurfaceCache> capCaches = new Dictionary<IntPtr, SnowSurfaceCache>();

        private readonly double[] groundSpanLeft = new double[1];
        private readonly double[] groundSpanRight = new double[1];

        private SnowSurfaceCache groundCache;
        private D2D1.Bitmap1 flakeSprite;
        private D2D1.Bitmap1 glintSprite;
        private D2D1.Bitmap1 dropSprite;

        private readonly bool noGlint = Environment.GetEnvironmentVariable("SNOW_NOGLINT") == "1";
        private readonly bool noWet = Environment.GetEnvironmentVariable("SNOW_NOWET") == "1";
        private readonly bool noRim = Environment.GetEnvironmentVariable("SNOW_NORIM") == "1";
        private readonly bool noThrottle = Environment.GetEnvironmentVariable("SNOW_NOTHROTTLE") == "1";
        private readonly bool syncPresent = Environment.GetEnvironmentVariable("SNOW_VSYNC") == "1";

        private int renderCount;
        private double simMs;
        private double renderMs;
        private double presentMs;
        private double endDrawMs;
        private double costEma;
        private bool overloaded;
        private double surfaceCacheMs;
        private int chunksRebuilt;
        private double maxChunkAgeMs;

        /// <summary>Upper bound of the ground drift, same rule the physics uses (DIP).</summary>
        private double GroundLimit
        {
            get { return Engine.GroundLimit; }
        }

        public SnowEngine Engine;
        private readonly FestiveWorld festiveWorld;
        private readonly FestiveRenderer festiveRenderer;
        private D2D1.Bitmap1 festiveCache;
        private bool hasFestiveCache;
        private int festiveCacheAge;
        private readonly int festiveMainEvery;
        private readonly int festiveSecondaryEvery;
        private long lastUpdateTicks;

        /// <summary>
        /// The overlay on the primary monitor keeps the full frame rate. The others present on
        /// every other frame, phases offset, so one frame never commits more than two surfaces.
        /// </summary>
        public bool IsPrimary;

        /// <summary>Phase among the secondary overlays; -1 means present every frame.</summary>
        public int StaggerIndex = -1;

        private long frameNo;
        private long skippedPresents;

        /// <summary>Frames this overlay skipped to keep the per-frame commit count at two.</summary>
        public long SkippedPresents { get { return skippedPresents; } }

        public GdiRectangle Bounds { get { return bounds; } }
        public double Scale { get { return scale; } }

        public GpuOverlayWindow(GpuContext gpu, WindowTracker tracker, GdiRectangle physicalBounds, uint dpi, uint systemDpi, SnowSettings settings, int seed, FestiveSettings festive = null)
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
            CreateGlintSprite();
            CreateDropSprite();

            Engine = new SnowEngine(dipWidth, dipHeight, settings, seed);
            if (festive != null)
            {
                festiveWorld = new FestiveWorld(Engine, dipWidth, dipHeight, festive, seed + 7919);
                festiveRenderer = new FestiveRenderer(gpu, festiveWorld);
            }
            int mainEvery, secondaryEvery;
            if (!int.TryParse(Environment.GetEnvironmentVariable("SNOW_FESTIVE_MAIN_EVERY"), out mainEvery) || mainEvery < 1) mainEvery = 2;
            if (!int.TryParse(Environment.GetEnvironmentVariable("SNOW_FESTIVE_SECONDARY_EVERY"), out secondaryEvery) || secondaryEvery < 1) secondaryEvery = 4;
            festiveMainEvery = mainEvery;
            festiveSecondaryEvery = secondaryEvery;
            ledgeManager = new LedgeManager(tracker, Engine, physicalBounds, scale);

            groundSpanLeft[0] = 0;
            groundSpanRight[0] = dipWidth;
            groundCache = new SnowSurfaceCache(gpu.D2dFactory);
            groundCache.Skirt = 0;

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
            frameNo++;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            double dt = lastUpdateTicks == 0 ? 1.0 / 60.0 : (t0 - lastUpdateTicks) / (double)System.Diagnostics.Stopwatch.Frequency;
            lastUpdateTicks = t0;
            ledgeManager.Sync();
            double localX = (cursorX - bounds.X) / scale;
            double localY = (cursorY - bounds.Y) / scale;
            Engine.OnMouse(localX, localY);
            if (festiveWorld != null)
            {
                FestiveSettings fs = festiveWorld.Settings;
                bool festive = fs != null && fs.Enabled;
                Engine.WindBias = festive ? Math.Max(-1.0, Math.Min(1.0, fs.WindBias)) : 0.0;
                Engine.AllowWindowSnow = !festive || fs.SnowOnWindows;
                Engine.AllowGroundSnow = !festive || fs.SnowOnTaskbar;
            }
            Engine.Update();
            if (festiveWorld != null)
            {
                bool inside = cursorX >= bounds.X && cursorX <= bounds.X + bounds.Width &&
                              cursorY >= bounds.Y && cursorY <= bounds.Y + bounds.Height;
                festiveWorld.Update(dt, localX, localY, inside, IsPrimary && inside);
            }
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
            // Two independent reasons to sit a frame out, both about how many surfaces
            // reach DWM per frame and how much GPU time each one already costs.
            // 1. Secondary monitors take every other frame, phased, so a frame commits at
            //    most two surfaces instead of three.
            // 2. Any overlay whose flush plus commit already costs real GPU time drops to
            //    30 fps until it settles again, which keeps a saturated integrated GPU
            //    from turning into visible stutter everywhere else on the desktop.
            int phase = StaggerIndex > 0 ? StaggerIndex : 0;
            if (!noThrottle && frameNo > 0 && ((frameNo + phase) & 1) != 0 && (StaggerIndex >= 0 || overloaded))
            {
                skippedPresents++;
                return;
            }

            D2D1.DeviceContext ctx = gpu.Context;
            renderCount++;
            if (festiveRenderer != null)
            {
                if (festiveCache == null)
                {
                    D2D1.BitmapProperties1 cacheProps = new D2D1.BitmapProperties1();
                    cacheProps.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
                    cacheProps.DpiX = 96;
                    cacheProps.DpiY = 96;
                    cacheProps.BitmapOptions = D2D1.BitmapOptions.Target;
                    festiveCache = new D2D1.Bitmap1(ctx,new SharpDX.Size2(dipWidth, dipHeight), cacheProps);
                }
                // 静态层需要先离屏烘焙；此时尚未开始本帧的 BeginDraw，可安全切换目标。
                if (festiveWorld.CabinScreenSaverActive) festiveRenderer.PrepareCabinResources();
                else festiveRenderer.PrepareTreeCaches();
                int every = IsPrimary ? festiveMainEvery : festiveSecondaryEvery;
                if (!hasFestiveCache || festiveCacheAge >= every)
                {
                    ctx.Target = festiveCache;
                    ctx.BeginDraw();
                    ctx.Clear(null);
                    ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
                    festiveRenderer.Draw(ctx);
                    ctx.EndDraw();
                    hasFestiveCache = true;
                    festiveCacheAge = 0;
                }
                else
                {
                    festiveCacheAge++;
                }
            }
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
                swapChain.Present(syncPresent ? 1 : 0, DXGI.PresentFlags.None);
                return;
            }

            long c0 = System.Diagnostics.Stopwatch.GetTimestamp();
            maxChunkAgeMs = 0;
            SnowChunkBudget budget = new SnowChunkBudget(SnowLook.MaxChunksPerFrame);

            if (Engine.AllowWindowSnow)
            {
                DrawContactShadows(ctx);
                DrawWindowCaps(ctx, budget);
            }
            if (Engine.AllowGroundSnow)
            {
                DrawGround(ctx, budget);
                if (!noWet) DrawWetFilm(ctx);
                if (!noGlint) DrawGlints(ctx);
            }
            DrawFlakes(ctx, false);
            DrawClumps(ctx);
            DrawParticles(ctx);
            DrawFlakes(ctx, true);
            ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
            if (festiveCache != null)
            {
                ctx.DrawBitmap(festiveCache, new RawRectangleF(0f, 0f, dipWidth, dipHeight), 1f, D2D1.BitmapInterpolationMode.Linear);
            }

            long c1 = System.Diagnostics.Stopwatch.GetTimestamp();
            double hz = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            surfaceCacheMs = (c1 - c0) / hz;
            chunksRebuilt = budget.Rebuilt;

            long e0 = System.Diagnostics.Stopwatch.GetTimestamp();
            ctx.EndDraw();
            long e1 = System.Diagnostics.Stopwatch.GetTimestamp();
            endDrawMs = (e1 - e0) / hz;
            if (renderCount % 120 == 0)
            {
                int withSnow = 0;
                double maxCap = 0;
                System.Text.StringBuilder summary = new System.Text.StringBuilder();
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
                    if (pair.Value.View.SpanCount > 0)
                    {
                        summary.Append(" [top=").Append(pair.Value.View.Top.ToString("F1"))
                            .Append(" maxVis=").Append(MaxOf(pair.Value.View.Shown).ToString("F2"))
                            .Append(" maxWet=").Append(MaxOf(pair.Value.View.Wet).ToString("F2"))
                            .Append("]");
                    }
                }
                DebugLog.Write("caps ledges=" + ledgeManager.Ledges.Count + " withSnow=" + withSnow +
                    " maxCap=" + maxCap.ToString("F2") +
                    " groundVis=" + MaxOf(Engine.GroundVis).ToString("F2") +
                    " wetMax=" + MaxOf(Engine.GroundWet).ToString("F2") +
                    " clumps=" + Engine.Clumps.Count + " inflight=" + Engine.ShedInFlight.ToString("F1") + " released=" + Engine.ShedReleased.ToString("F1") + " landed=" + Engine.ShedLanded.ToString("F1") + " lost=" + Engine.ShedLost.ToString("F1") + " maxFallen=" + MaxFallen() + " corner=" + Engine.RelCorner.ToString("F1") + " absorb=" + Engine.RelAbsorb.ToString("F1") + " spill=" + (Engine.Settings.LedgeSpill ? 1 : 0) + " cap=" + Engine.RelCap.ToString("F1") + " lag=" + Engine.RelLag.ToString("F1") +
                    " simMs=" + simMs.ToString("F2") + " renderMs=" + renderMs.ToString("F2") +
                    " chunks=" + (groundCache == null ? 0 : groundCache.ChunkCount) +
                    " rebuilt=" + chunksRebuilt + " maxChunkAgeMs=" + maxChunkAgeMs.ToString("F2") +
                    " surfaceCacheMs=" + surfaceCacheMs.ToString("F2") + " capAge=" + CapMaxAge().ToString("F2") + " gRB=" + (groundCache == null ? 0 : groundCache.LastRebuildMs).ToString("F2") + " gDR=" + (groundCache == null ? 0 : groundCache.LastDrawMs).ToString("F2") + " cRB=" + CacheTiming(true).ToString("F2") + " cDR=" + CacheTiming(false).ToString("F2") + " groundChunks[" + (groundCache == null ? "null" : groundCache.Describe()) + "]" + summary.ToString());
            }
            long p0 = System.Diagnostics.Stopwatch.GetTimestamp();
            swapChain.Present(syncPresent ? 1 : 0, DXGI.PresentFlags.None);
            presentMs = (System.Diagnostics.Stopwatch.GetTimestamp() - p0) / hz;

            // Flush plus commit is what actually waits on the GPU. Track it so a monitor
            // that cannot keep up lowers its own rate instead of dragging the desktop down.
            double cost = endDrawMs + presentMs;
            costEma = costEma == 0.0 ? cost : costEma * 0.9 + cost * 0.1;
            if (costEma > 6.0) overloaded = true;
            else if (costEma < 3.0) overloaded = false;
        }

        /// <summary>Simulation milliseconds for the last Update, for the stall report.</summary>
        public double SimMs { get { return simMs; } }
        public long RenderCount { get { return renderCount; } }

        /// <summary>Draw milliseconds for the last Update, includes EndDraw and Present.</summary>
        public double RenderMs { get { return renderMs; } }

        /// <summary>Milliseconds D2D spent flushing the batch in the last frame.</summary>
        public double EndDrawMs { get { return endDrawMs; } }

        /// <summary>Milliseconds DXGI spent in Present in the last frame.</summary>
        public double PresentMs { get { return presentMs; } }

        /// <summary>
        /// A soft dark band under every visible ridge. Without it the snow reads as a sticker
        /// on the title bar instead of sitting on top of it.
        /// </summary>
        private void DrawContactShadows(D2D1.DeviceContext ctx)
        {
            if (ledgeManager.Ledges.Count == 0) return;
            D2D1.LinearGradientBrush shadow = gpu.ShadowBrush;
            shadow.StartPoint = new Vector2(0f, 0f);
            shadow.EndPoint = new Vector2(0f, (float)SnowLook.ShadowDepth);

            foreach (KeyValuePair<IntPtr, LedgeManager.LedgeState> pair in ledgeManager.Ledges)
            {
                LedgeView view = pair.Value.View;
                if (view.SpanCount == 0 || view.Shown == null) continue;
                if (!HasSnow(view.Shown, 0.04)) continue;

                ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, (float)view.Left, (float)view.Top);
                for (int s = 0; s < view.SpanCount; s++)
                {
                    double u0 = view.SpanLeft[s] - view.Left;
                    double u1 = view.SpanRight[s] - view.Left;
                    if (u1 - u0 < 0.5) continue;
                    // One rectangle per visible span: the gradient is vertical, so there is no
                    // need to issue one fill per column.
                    ctx.FillRectangle(new RawRectangleF((float)u0, 0f, (float)u1, (float)SnowLook.ShadowDepth), shadow);
                }
            }
            ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
        }

        /// <summary>The snow that piled up on the bottom of the screen.</summary>
        private void DrawGround(D2D1.DeviceContext ctx, SnowChunkBudget budget)
        {
            if (!Engine.AllowGroundSnow) return;
            double[] heights = Engine.GroundVis;
            int n = heights.Length;
            if (n < 2 || groundCache == null) return;

            double maxH = 0;
            for (int i = 0; i < n; i++) { if (heights[i] > maxH) maxH = heights[i]; }
            double limit = GroundLimit;
            double depth = Math.Max(maxH, 0.5 * limit);

            groundCache.Sync(heights, groundSpanLeft, groundSpanRight, 1, 0, dipHeight, depth);
            groundCache.Rebuild(heights, budget);
            if (groundCache.MaxDirtyAgeMs > maxChunkAgeMs) maxChunkAgeMs = groundCache.MaxDirtyAgeMs;
            groundCache.Draw(ctx, gpu.BodyBrush, noRim ? null : gpu.RimOuter, noRim ? null : gpu.RimGlow, noRim ? null : gpu.RimInner);
        }

        /// <summary>
        /// The snow ridges that sit on the top edges of the visible windows. Every ridge is
        /// drawn only on the parts of the edge that are not covered by another window.
        /// </summary>
        private void DrawWindowCaps(D2D1.DeviceContext ctx, SnowChunkBudget budget)
        {
            if (!Engine.AllowWindowSnow) return;
            DropStaleCaches();
            if (ledgeManager.Ledges.Count == 0) return;

            foreach (KeyValuePair<IntPtr, LedgeManager.LedgeState> pair in ledgeManager.Ledges)
            {
                LedgeView view = pair.Value.View;
                double[] heights = view.Shown;
                if (heights == null || heights.Length < 2 || view.SpanCount == 0)
                {
                    DropCache(pair.Key);
                    continue;
                }
                if (!HasSnow(heights, 0.04))
                {
                    continue;
                }

                SnowSurfaceCache cache;
                if (!capCaches.TryGetValue(pair.Key, out cache))
                {
                    cache = new SnowSurfaceCache(gpu.D2dFactory);
                    cache.Skirt = SnowLook.CapSkirt;
                    capCaches[pair.Key] = cache;
                }

                double maxH = 0;
                for (int b = 0; b < heights.Length; b++) { if (heights[b] > maxH) maxH = heights[b]; }
                double depth = Math.Max(maxH, 0.5 * Engine.MaxDepth);

                cache.Sync(heights, view.SpanLeft, view.SpanRight, view.SpanCount, view.Left, view.Top, depth);
                cache.Rebuild(heights, budget);
                if (cache.MaxDirtyAgeMs > maxChunkAgeMs) maxChunkAgeMs = cache.MaxDirtyAgeMs;
                cache.Draw(ctx, gpu.BodyBrush, noRim ? null : gpu.RimOuter, noRim ? null : gpu.RimGlow, noRim ? null : gpu.RimInner);
            }
        }

        private static bool HasSnow(double[] heights, double threshold)
        {
            if (heights == null) return false;
            for (int i = 0; i < heights.Length; i++)
            {
                if (heights[i] > threshold) return true;
            }
            return false;
        }

        private double CacheTiming(bool rebuild)
        {
            double sum = 0;
            foreach (KeyValuePair<IntPtr, SnowSurfaceCache> pair in capCaches)
            {
                sum += rebuild ? pair.Value.LastRebuildMs : pair.Value.LastDrawMs;
            }
            return sum;
        }

        private double CapMaxAge()
        {
            double max = 0;
            foreach (KeyValuePair<IntPtr, SnowSurfaceCache> pair in capCaches)
            {
                if (pair.Value.MaxDirtyAgeMs > max) max = pair.Value.MaxDirtyAgeMs;
            }
            return max;
        }

        private double MaxFallen()
        {
            double max = 0;
            for (int i = 0; i < Engine.Clumps.Count; i++) { if (Engine.Clumps[i].Fallen > max) max = Engine.Clumps[i].Fallen; }
            return max;
        }

        private static double MaxOf(double[] values)
        {
            if (values == null) return 0;
            double max = 0;
            for (int i = 0; i < values.Length; i++) { if (values[i] > max) max = values[i]; }
            return max;
        }

        /// <summary>
        /// Small deterministic sparkles on the snow surface: this is what makes the pile read
        /// as crystals instead of a painted shape. Anchors are hashed per bucket, so they do
        /// not jump around between frames.
        /// </summary>
        private void DrawGlints(D2D1.DeviceContext ctx)
        {
            if (glintSprite == null) return;
            int drawn = 0;

            drawn = DrawGlintsFor(ctx, Engine.GroundVis, 0x534E4F57, 0, dipHeight, drawn);

            foreach (KeyValuePair<IntPtr, LedgeManager.LedgeState> pair in ledgeManager.Ledges)
            {
                LedgeView view = pair.Value.View;
                if (view.Shown == null) continue;
                int key = pair.Key.ToInt32();
                drawn = DrawGlintsFor(ctx, view.Shown, key, view.Left, view.Top, drawn);
                if (drawn >= 48) return;
            }
        }

        private int DrawGlintsFor(D2D1.DeviceContext ctx, double[] heights, int key,
                                  double originX, double baseY, int drawn)
        {
            if (heights == null) return drawn;
            for (int i = 0; i < heights.Length; i++)
            {
                if (drawn >= 48) return drawn;
                if (heights[i] < 2.5) continue;
                if (SnowLook.Hash01(key, i) >= 0.11) continue;

                double h1 = SnowLook.Hash01(key + 7, i);
                double h2 = SnowLook.Hash01(key + 13, i);
                double h3 = SnowLook.Hash01(key + 29, i);
                double radius = 1.8 + 2.0 * h1;
                double omega = 1.6 + 2.6 * h2;
                double phase = h3 * Math.PI * 2.0;
                double pulse = Math.Sin(omega * Engine.Time + phase);
                if (pulse <= 0) continue;
                float alpha = (float)(0.85 * Math.Pow(pulse, 6.0));
                if (alpha <= 0.02f) continue;

                float x = (float)(originX + (i + 0.5) * SnowEngine.SPACING);
                float y = (float)(baseY - heights[i]);
                float r = (float)radius;
                ctx.DrawBitmap(glintSprite,
                    new RawRectangleF(x - r, y - r, x + r, y + r),
                    alpha, D2D1.BitmapInterpolationMode.Linear);
                drawn++;
            }
            return drawn;
        }

        /// <summary>
        /// Still-wet snow just below the surface. Melted snow reads darker until it dries,
        /// which is what makes a cursor trail look like melting instead of erasing.
        /// </summary>
        private void DrawWetFilm(D2D1.DeviceContext ctx)
        {
            int budget = 64;
            budget = DrawWetFor(ctx, Engine.GroundVis, Engine.GroundWet, 0, dipHeight, budget);
            if (budget <= 0) return;
            foreach (KeyValuePair<IntPtr, LedgeManager.LedgeState> pair in ledgeManager.Ledges)
            {
                LedgeView view = pair.Value.View;
                budget = DrawWetFor(ctx, view.Shown, view.Wet, view.Left, view.Top, budget);
                if (budget <= 0) break;
            }
            ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
        }

        private int DrawWetFor(D2D1.DeviceContext ctx, double[] vis, double[] wet,
                               double originX, double baseY, int budget)
        {
            if (vis == null || wet == null) return budget;
            int n = Math.Min(vis.Length, wet.Length);
            if (n == 0) return budget;
            ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, (float)originX, (float)baseY);
            for (int i = 0; i < n && budget > 0; i++)
            {
                if (wet[i] <= 0.05) continue;
                double w = Math.Min(wet[i], 2.5);
                float alpha = (float)Math.Min(0.5, wet[i] * 0.35);
                if (alpha <= 0.01f) continue;
                double surface = vis[i] > 0.02 ? vis[i] : 0.0;
                gpu.WetBrush.Opacity = alpha;
                ctx.FillRectangle(new RawRectangleF(
                    (float)(i * SnowEngine.SPACING), (float)(-surface),
                    (float)((i + 1) * SnowEngine.SPACING), (float)(-surface + w)), gpu.WetBrush);
                budget--;
            }
            return budget;
        }

        /// <summary>Falling clumps of snow: a big soft ball plus a slightly offset small one.</summary>
        private void DrawClumps(D2D1.DeviceContext ctx)
        {
            if (flakeSprite == null) return;
            List<Clump> clumps = Engine.Clumps;
            for (int i = 0; i < clumps.Count; i++)
            {
                Clump c = clumps[i];
                if (c.R <= 0.1 || c.Hold > 0.5) continue;
                float r = (float)c.R;
                ctx.DrawBitmap(flakeSprite,
                    new RawRectangleF((float)c.X - r, (float)c.Y - r, (float)c.X + r, (float)c.Y + r),
                    0.95f, D2D1.BitmapInterpolationMode.Linear);
                float rs = r * 0.62f;
                float ox = (float)c.X + r * 0.35f;
                float oy = (float)c.Y - r * 0.2f;
                ctx.DrawBitmap(flakeSprite,
                    new RawRectangleF(ox - rs, oy - rs, ox + rs, oy + rs),
                    0.8f, D2D1.BitmapInterpolationMode.Linear);
            }
        }
        private void DrawFlakes(D2D1.DeviceContext ctx, bool near)
        {
            if (flakeSprite == null) return;
            List<Flake> flakes = Engine.Flakes;
            for (int i = 0; i < flakes.Count; i++)
            {
                Flake f = flakes[i];
                if (f.R <= 0.05) continue;
                if ((f.Depth > 0.6) != near) continue;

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
            List<Particle> particles = Engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                if (p.R <= 0.05 || p.Life <= 0) continue;
                D2D1.Bitmap1 sprite = p.Kind == 1 ? dropSprite : flakeSprite;
                if (sprite == null) continue;
                float alpha = (float)(0.85 * p.Life);
                if (p.Kind == 1) alpha = (float)(0.95 * p.Life);
                if (alpha <= 0.02f) continue;
                float r = (float)p.R;
                ctx.DrawBitmap(sprite,
                    new RawRectangleF((float)p.X - r, (float)p.Y - r, (float)p.X + r, (float)p.Y + r),
                    alpha, D2D1.BitmapInterpolationMode.Linear);
            }
        }

        private void DropCache(IntPtr hwnd)
        {
            SnowSurfaceCache cache;
            if (!capCaches.TryGetValue(hwnd, out cache)) return;
            cache.Dispose();
            capCaches.Remove(hwnd);
        }

        /// <summary>Frees the geometry of windows that are not on this screen any more.</summary>
        private void DropStaleCaches()
        {
            if (capCaches.Count == 0) return;
            List<IntPtr> stale = null;
            foreach (KeyValuePair<IntPtr, SnowSurfaceCache> pair in capCaches)
            {
                if (ledgeManager.Ledges.ContainsKey(pair.Key)) continue;
                if (stale == null) stale = new List<IntPtr>();
                stale.Add(pair.Key);
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++) DropCache(stale[i]);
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

                flakeSprite = CreateSpriteBitmap(pixels, size);
                DebugLog.Write("flake sprite created " + size + "x" + size);
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("flake sprite failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        /// <summary>4-point star used for the sparkles on the snow surface.</summary>
        private void CreateGlintSprite()
        {
            const int size = 32;
            try
            {
                byte[] pixels = new byte[size * size * 4];
                double center = size / 2.0;
                double radius = size / 2.0;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        double dx = (x + 0.5 - center) / radius;
                        double dy = (y + 0.5 - center) / radius;
                        double ax = Math.Abs(dx);
                        double ay = Math.Abs(dy);
                        double armH = Math.Max(0.0, 1.0 - ax) * Math.Max(0.0, 1.0 - ay / 0.18);
                        double armV = Math.Max(0.0, 1.0 - ay) * Math.Max(0.0, 1.0 - ax / 0.18);
                        double d = Math.Sqrt(dx * dx + dy * dy);
                        double core = Math.Exp(-(d / 0.25) * (d / 0.25));
                        double alpha = Math.Min(1.0, Math.Max(armH, armV) + core);
                        WritePremultiplied(pixels, size, x, y, alpha, 1f, 1f, 1f);
                    }
                }
                glintSprite = CreateSpriteBitmap(pixels, size);
                DebugLog.Write("glint sprite created " + size + "x" + size);
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("glint sprite failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        /// <summary>Soft blue-white blob used for water drops.</summary>
        private void CreateDropSprite()
        {
            const int size = 32;
            try
            {
                byte[] pixels = new byte[size * size * 4];
                double center = size / 2.0;
                double radius = size / 2.0;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        double dx = x + 0.5 - center;
                        double dy = y + 0.5 - center;
                        double t = Math.Sqrt(dx * dx + dy * dy) / radius;
                        double alpha;
                        if (t <= 0.35) alpha = 1.0;
                        else if (t >= 1.0) alpha = 0.0;
                        else
                        {
                            double s = (t - 0.35) / 0.65;
                            alpha = 1.0 - (s * s * (3.0 - 2.0 * s));
                        }
                        WritePremultiplied(pixels, size, x, y, alpha, SnowLook.DropR, SnowLook.DropG, SnowLook.DropB);
                    }
                }
                dropSprite = CreateSpriteBitmap(pixels, size);
                DebugLog.Write("drop sprite created " + size + "x" + size);
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("drop sprite failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private static void WritePremultiplied(byte[] pixels, int size, int x, int y, double alpha, float r, float g, float b)
        {
            int a = (int)(alpha * 255.0 + 0.5);
            if (a < 0) a = 0;
            if (a > 255) a = 255;
            int off = (y * size + x) * 4;
            pixels[off] = (byte)(b * 255f * alpha);      // B
            pixels[off + 1] = (byte)(g * 255f * alpha);  // G
            pixels[off + 2] = (byte)(r * 255f * alpha);  // R
            pixels[off + 3] = (byte)a;                   // A
        }

        private D2D1.Bitmap1 CreateSpriteBitmap(byte[] pixels, int size)
        {
            D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
            props.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
            props.DpiX = 96;
            props.DpiY = 96;
            props.BitmapOptions = D2D1.BitmapOptions.None;

            using (DataStream stream = new DataStream(pixels.Length, true, true))
            {
                stream.Write(pixels, 0, pixels.Length);
                stream.Seek(0, System.IO.SeekOrigin.Begin);
                return new D2D1.Bitmap1(gpu.Context, new Size2(size, size), stream, size * 4, props);
            }
        }

        public void ApplySettings(SnowSettings settings)
        {
            Engine.ApplySettings(settings);
        }

        public void ApplyFestiveSettings(FestiveSettings settings)
        {
            if (festiveWorld != null && settings != null) festiveWorld.ApplySettings(settings);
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
                if (glintSprite != null) glintSprite.Dispose();
                if (dropSprite != null) dropSprite.Dispose();
                if (festiveCache != null) { festiveCache.Dispose(); festiveCache = null; }
                if (festiveRenderer != null) festiveRenderer.Dispose();
                if (groundCache != null) { groundCache.Dispose(); groundCache = null; }
                foreach (SnowSurfaceCache cap in capCaches.Values) cap.Dispose();
                capCaches.Clear();
                if (compositionTarget != null) compositionTarget.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}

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
        private readonly List<SnowLedge> visibleLedges = new List<SnowLedge>();
        private readonly Dictionary<IntPtr, LedgeView> ledgeViews = new Dictionary<IntPtr, LedgeView>();
        private readonly Dictionary<IntPtr, D2D1.PathGeometry> capGeometries = new Dictionary<IntPtr, D2D1.PathGeometry>();
        private readonly Dictionary<IntPtr, double[]> capSnapshots = new Dictionary<IntPtr, double[]>();
        private int shedVersion;
        private int renderCount;
        private D2D1.PathGeometry snowGeometry;
        private double[] snowSnapshot;
        private const double SnowEpsilon = 0.15;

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

            Engine = new SnowEngine(dipWidth, dipHeight, settings, seed);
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
            SyncLedges();
            ProcessShed();
            double localX = (cursorX - bounds.X) / scale;
            double localY = (cursorY - bounds.Y) / scale;
            Engine.OnMouse(localX, localY);
            Engine.Update();
            Render();
        }

        /// <summary>Map the tracked window top edges into this overlay's DIP space.</summary>
        private void SyncLedges()
        {
            if (tracker == null) return;
            tracker.Collect(bounds, visibleLedges);

            List<LedgeView> engineLedges = Engine.Ledges;
            engineLedges.Clear();

            for (int i = 0; i < visibleLedges.Count; i++)
            {
                SnowLedge ledge = visibleLedges[i];
                LedgeView view;
                if (!ledgeViews.TryGetValue(ledge.Hwnd, out view))
                {
                    view = new LedgeView();
                    ledgeViews[ledge.Hwnd] = view;
                }
                view.Source = ledge;
                view.Left = (ledge.Left - bounds.X) / scale;
                view.Right = (ledge.Right - bounds.X) / scale;
                view.Top = (ledge.Top - bounds.Y) / scale;
                int buckets = (int)Math.Ceiling((view.Right - view.Left) / SnowEngine.SPACING) + 1;
                ledge.EnsureBuckets(buckets);
                engineLedges.Add(view);
            }
        }

        /// <summary>Snow that was shaken off moved/closed windows falls as particles.</summary>
        private void ProcessShed()
        {
            if (tracker == null || shedVersion == tracker.ShedVersion) return;
            shedVersion = tracker.ShedVersion;
            List<SnowLedge> queue = tracker.ShedQueue;
            for (int i = 0; i < queue.Count; i++)
            {
                SnowLedge old = queue[i];
                if (old.Top < bounds.Top || old.Top >= bounds.Bottom) continue;
                if (old.Right <= bounds.Left || old.Left >= bounds.Right) continue;
                LedgeView probe = new LedgeView();
                probe.Source = old;
                probe.Left = (old.Left - bounds.X) / scale;
                probe.Right = (old.Right - bounds.X) / scale;
                probe.Top = (old.Top - bounds.Y) / scale;
                Engine.ShedLedge(probe);
            }
        }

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

            List<Flake> flakes = Engine.Flakes;
            for (int i = 0; i < flakes.Count; i++)
            {
                Flake f = flakes[i];
                if (f.R <= 0.05) continue;
                DrawSoftFlake(ctx, f.X, f.Y, f.R, 1f);
            }

            List<Particle> particles = Engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                if (p.R <= 0.05 || p.Life <= 0) continue;
                DrawSoftFlake(ctx, p.X, p.Y, p.R, (float)p.Life);
            }

            DrawSnow(ctx, brush);
            DrawWindowCaps(ctx, brush);
            ctx.EndDraw();
            if (renderCount % 120 == 0)
            {
                int withSnow = 0;
                double maxCap = 0;
                for (int i = 0; i < visibleLedges.Count; i++)
                {
                    double[] hh = visibleLedges[i].Heights;
                    if (hh == null) continue;
                    bool any = false;
                    for (int b = 0; b < hh.Length; b++)
                    {
                        if (hh[b] > 0.1) { any = true; if (hh[b] > maxCap) maxCap = hh[b]; }
                    }
                    if (any) withSnow++;
                }
                DebugLog.Write("caps ledges=" + visibleLedges.Count + " withSnow=" + withSnow + " maxCap=" + maxCap.ToString("F2"));
            }
           swapChain.Present(0, DXGI.PresentFlags.None);
        }

        private void DrawSnow(D2D1.DeviceContext ctx, D2D1.SolidColorBrush brush)
        {
            double[] heights = Engine.SnowHeight;
            int n = heights.Length;
            if (n < 2) return;

            bool rebuild = snowGeometry == null || snowSnapshot == null || snowSnapshot.Length != n;
            if (!rebuild)
            {
                for (int i = 0; i < n; i++)
                {
                    if (Math.Abs(heights[i] - snowSnapshot[i]) > SnowEpsilon)
                    {
                        rebuild = true;
                        break;
                    }
                }
            }

            if (rebuild)
            {
                if (snowGeometry != null)
                {
                    snowGeometry.Dispose();
                    snowGeometry = null;
                }
                D2D1.PathGeometry geometry = new D2D1.PathGeometry(gpu.D2dFactory);
                using (D2D1.GeometrySink sink = geometry.Open())
                {
                    sink.BeginFigure(new Vector2(0f, dipHeight), D2D1.FigureBegin.Filled);
                    sink.AddLine(new Vector2(0f, (float)(dipHeight - heights[0])));

                    for (int i = 1; i < n - 1; i++)
                    {
                        float x1 = (float)(i * SnowEngine.SPACING);
                        float x2 = (float)((i + 1) * SnowEngine.SPACING);
                        float y1 = (float)(dipHeight - heights[i]);
                        float y2 = (float)(dipHeight - heights[i + 1]);
                        D2D1.QuadraticBezierSegment segment = new D2D1.QuadraticBezierSegment();
                        segment.Point1 = new Vector2(x1, y1);
                        segment.Point2 = new Vector2((x1 + x2) / 2f, (y1 + y2) / 2f);
                        sink.AddQuadraticBezier(segment);
                    }

                    sink.AddLine(new Vector2(dipWidth, (float)(dipHeight - heights[n - 1])));
                    sink.AddLine(new Vector2(dipWidth, dipHeight));
                    sink.EndFigure(D2D1.FigureEnd.Closed);
                    sink.Close();
                }
                snowGeometry = geometry;
                if (snowSnapshot == null || snowSnapshot.Length != n) snowSnapshot = new double[n];
                Array.Copy(heights, snowSnapshot, n);
            }

            ctx.FillGeometry(snowGeometry, brush);
        }

        /// <summary>Draw one flake: soft halo plus a bright core.</summary>
        private void DrawSoftFlake(D2D1.DeviceContext ctx, double x, double y, double r, float alpha)
        {
            if (r <= 0.05f || alpha <= 0.01f) return;
            D2D1.SolidColorBrush brush = gpu.Brush;
            float fr = (float)r;
            float halo = fr * 2.0f;
            brush.Opacity = 0.10f * alpha;
            ctx.FillEllipse(new D2D1.Ellipse(new Vector2((float)x, (float)y), halo, halo), brush);
            brush.Opacity = 0.9f * alpha;
            ctx.FillEllipse(new D2D1.Ellipse(new Vector2((float)x, (float)y), fr, fr), brush);
            brush.Opacity = 0.9f;
        }

        /// <summary>Snow caps sitting on top of visible windows.</summary>
        private void DrawWindowCaps(D2D1.DeviceContext ctx, D2D1.SolidColorBrush brush)
        {
            if (visibleLedges.Count == 0) return;
            for (int i = 0; i < visibleLedges.Count; i++)
            {
                SnowLedge ledge = visibleLedges[i];
                double[] heights = ledge.Heights;
                if (heights == null || heights.Length < 2) continue;

                bool any = false;
                for (int b = 0; b < heights.Length; b++)
                {
                    if (heights[b] > 0.05)
                    {
                        any = true;
                        break;
                    }
                }
                if (!any) continue;

                double left = (ledge.Left - bounds.X) / scale;
                double right = (ledge.Right - bounds.X) / scale;
                double top = (ledge.Top - bounds.Y) / scale;
                if (right - left < 12) continue;

                D2D1.PathGeometry geometry;
                if (!capGeometries.TryGetValue(ledge.Hwnd, out geometry) || geometry == null
                    || !CapMatches(ledge, heights, left, right, top))
                {
                    geometry = BuildCap(ledge, heights, left, right, top);
                }
                ctx.FillGeometry(geometry, brush);
            }
        }

        private bool CapMatches(SnowLedge ledge, double[] heights, double left, double right, double top)
        {
            double[] snap;
            if (!capSnapshots.TryGetValue(ledge.Hwnd, out snap) || snap == null || snap.Length != heights.Length) return false;
            for (int b = 0; b < heights.Length; b++)
            {
                if (Math.Abs(heights[b] - snap[b]) > 0.12) return false;
            }
            return true;
        }

        private D2D1.PathGeometry BuildCap(SnowLedge ledge, double[] heights, double left, double right, double top)
        {
            D2D1.PathGeometry old;
            if (capGeometries.TryGetValue(ledge.Hwnd, out old) && old != null) old.Dispose();

            int n = heights.Length;
            D2D1.PathGeometry geometry = new D2D1.PathGeometry(gpu.D2dFactory);
            using (D2D1.GeometrySink sink = geometry.Open())
            {
                sink.BeginFigure(new Vector2((float)left, (float)(top + 6)), D2D1.FigureBegin.Filled);
                sink.AddLine(new Vector2((float)left, (float)(top - heights[0])));
                for (int i = 1; i < n - 1; i++)
                {
                    float x1 = (float)(left + i * SnowEngine.SPACING);
                    float x2 = (float)(left + (i + 1) * SnowEngine.SPACING);
                    float y1 = (float)(top - heights[i]);
                    float y2 = (float)(top - heights[i + 1]);
                    D2D1.QuadraticBezierSegment segment = new D2D1.QuadraticBezierSegment();
                    segment.Point1 = new Vector2(x1, y1);
                    segment.Point2 = new Vector2((x1 + x2) / 2f, (y1 + y2) / 2f);
                    sink.AddQuadraticBezier(segment);
                }
                sink.AddLine(new Vector2((float)right, (float)(top - heights[n - 1])));
                sink.AddLine(new Vector2((float)right, (float)(top + 6)));
                sink.EndFigure(D2D1.FigureEnd.Closed);
                sink.Close();
            }
            capGeometries[ledge.Hwnd] = geometry;
            capSnapshots[ledge.Hwnd] = (double[])heights.Clone();
            return geometry;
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
                if (snowGeometry != null) snowGeometry.Dispose();
                foreach (D2D1.PathGeometry cap in capGeometries.Values) { if (cap != null) cap.Dispose(); }
                capGeometries.Clear();
                capSnapshots.Clear();
                if (compositionTarget != null) compositionTarget.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
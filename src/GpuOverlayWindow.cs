using System;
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
        private D2D1.PathGeometry snowGeometry;
        private double[] snowSnapshot;
        private const double SnowEpsilon = 0.15;

        public SnowEngine Engine;

        public GdiRectangle Bounds { get { return bounds; } }
        public double Scale { get { return scale; } }

        public GpuOverlayWindow(GpuContext gpu, GdiRectangle physicalBounds, uint dpi, uint systemDpi, SnowSettings settings, int seed)
        {
            this.gpu = gpu;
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
            double localX = (cursorX - bounds.X) / scale;
            double localY = (cursorY - bounds.Y) / scale;
            Engine.OnMouse(localX, localY);
            Engine.Update();
            Render();
        }

        private void Render()
        {
            D2D1.DeviceContext ctx = gpu.Context;
            ctx.Target = target;
            ctx.BeginDraw();
            ctx.Clear(null);

            D2D1.SolidColorBrush brush = gpu.Brush;
            brush.Opacity = 0.9f;

            System.Collections.Generic.List<Flake> flakes = Engine.Flakes;
            for (int i = 0; i < flakes.Count; i++)
            {
                Flake f = flakes[i];
                if (f.R <= 0.05) continue;
                ctx.FillEllipse(new D2D1.Ellipse(new Vector2((float)f.X, (float)f.Y), (float)f.R, (float)f.R), brush);
            }

            System.Collections.Generic.List<Particle> particles = Engine.Particles;
            for (int i = 0; i < particles.Count; i++)
            {
                Particle p = particles[i];
                if (p.R <= 0.05 || p.Life <= 0) continue;
                brush.Opacity = 0.9f * (float)p.Life;
                ctx.FillEllipse(new D2D1.Ellipse(new Vector2((float)p.X, (float)p.Y), (float)p.R, (float)p.R), brush);
            }
            brush.Opacity = 0.9f;

            DrawSnow(ctx, brush);
            ctx.EndDraw();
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
                if (compositionTarget != null) compositionTarget.Dispose();
            }
            catch (Exception)
            {
            }
        }
    }
}
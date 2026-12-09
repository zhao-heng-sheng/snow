using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// One transparent, click-through, always-on-top layered window per monitor.
    ///
    /// Two presentation modes are used so that the bitmap stays as small as possible while
    /// the picture still matches the original Canvas output (which is rendered at CSS/DIP size):
    ///
    ///  * DIP mode  - for monitors whose DPI equals the system DPI. The window is created from a
    ///                DPI-unaware thread context, so Windows/DWM scales the DIP-sized bitmap up to
    ///                the monitor's physical pixels - the same thing Chromium does when it
    ///                composites a CSS-sized canvas on a high-DPI screen.
    ///  * Native mode - for monitors with any other DPI. The bitmap is allocated at the monitor's
    ///                physical resolution (identical to DIP size on 100% monitors).
    /// </summary>
    public class OverlayWindow
    {
        public IntPtr Handle;
        public Rectangle PhysicalBounds;
        public double Scale;            // physical pixels per DIP for this window's content
        public int DipWidth, DipHeight; // engine coordinate space (DIP)
        public SnowEngine Engine;
        public SnowRenderer Renderer;
        public uint Dpi;
        public bool DipScaled;

        private IntPtr hdcMem;
        private IntPtr bits;
        private DibPool.Surface surface;
        private IntPtr sizePtr, srcPtr, blendPtr;
        private int bitmapWidth, bitmapHeight;

        private static ushort classAtom;
        private static IntPtr classNamePtr;
        private static readonly List<OverlayWindow> live = new List<OverlayWindow>();
        private static Native.WndProcDelegate wndProcKeepAlive;

        public OverlayWindow(Rectangle physicalBounds, uint dpi, uint systemDpi, SnowSettings settings, int seed)
        {
            PhysicalBounds = physicalBounds;
            Dpi = dpi;
            DipScaled = (dpi == systemDpi);
            if (systemDpi < 48) systemDpi = 96;
            if (dpi < 48) dpi = systemDpi;

            if (DipScaled)
            {
                Scale = dpi / 96.0;
                DipWidth = Math.Max(1, (int)Math.Round(physicalBounds.Width / Scale));
                DipHeight = Math.Max(1, (int)Math.Round(physicalBounds.Height / Scale));
                bitmapWidth = DipWidth;
                bitmapHeight = DipHeight;
            }
            else
            {
                Scale = 1.0; // 1 engine unit == 1 physical pixel for non-system-DPI monitors
                DipWidth = Math.Max(1, physicalBounds.Width);
                DipHeight = Math.Max(1, physicalBounds.Height);
                bitmapWidth = DipWidth;
                bitmapHeight = DipHeight;
            }

            EnsureClass();

            int exStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST |
                          Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;

            int winX, winY, winW, winH;
            IntPtr previous = IntPtr.Zero;
            if (DipScaled)
            {
                // Create the window in a DPI-unaware thread context so its logical size is
                // interpreted as DIP and DWM scales it to the physical monitor.
                previous = Native.SetThreadDpiAwarenessContext(new IntPtr(-1));
                winX = (int)Math.Round(physicalBounds.X / Scale);
                winY = (int)Math.Round(physicalBounds.Y / Scale);
                winW = DipWidth;
                winH = DipHeight;
            }
            else
            {
                previous = Native.SetThreadDpiAwarenessContext(new IntPtr(-4));
                winX = physicalBounds.X;
                winY = physicalBounds.Y;
                winW = DipWidth;
                winH = DipHeight;
            }

            Handle = Native.CreateWindowEx(exStyle, (IntPtr)classAtom, IntPtr.Zero, Native.WS_POPUP,
                winX, winY, winW, winH, IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            Native.SetThreadDpiAwarenessContext(previous == IntPtr.Zero ? new IntPtr(-4) : previous);
            if (Handle == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateWindowEx failed: " + Marshal.GetLastWin32Error());
            }
            live.Add(this);

            surface = DibPool.Acquire(bitmapWidth, bitmapHeight);
            hdcMem = surface.Hdc;
            bits = surface.Bits;

            sizePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.SIZE)));
            srcPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.POINT)));
            blendPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Native.BLENDFUNCTION)));
            Native.SIZE size = new Native.SIZE(winW, winH);
            Native.POINT src = new Native.POINT(0, 0);
            Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
            bf.BlendOp = Native.AC_SRC_OVER;
            bf.BlendFlags = 0;
            bf.SourceConstantAlpha = 255;
            bf.AlphaFormat = Native.AC_SRC_ALPHA;
            Marshal.StructureToPtr(size, sizePtr, false);
            Marshal.StructureToPtr(src, srcPtr, false);
            Marshal.StructureToPtr(bf, blendPtr, false);

            Engine = new SnowEngine(DipWidth, DipHeight, settings, seed);
            Renderer = new SnowRenderer(bits, DipWidth, DipHeight);

            DebugLog.Write("overlay hwnd=" + Handle + " bounds=" + physicalBounds + " dpi=" + dpi +
                " mode=" + (DipScaled ? "dip" : "native") + " bitmap=" + bitmapWidth + "x" + bitmapHeight);

            Renderer.Render(Engine);
            Present();
            Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
            Native.SetWindowPos(Handle, new IntPtr(Native.HWND_TOPMOST), 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        private static void EnsureClass()
        {
            if (classAtom != 0) return;
            wndProcKeepAlive = new Native.WndProcDelegate(WndProc);
            classNamePtr = Marshal.StringToHGlobalUni("SnowEffectOverlayWindow");
            Native.WNDCLASS wc = new Native.WNDCLASS();
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProcKeepAlive);
            wc.hInstance = Native.GetModuleHandle(null);
            wc.lpszClassName = classNamePtr;
            classAtom = Native.RegisterClass(ref wc);
            if (classAtom == 0)
            {
                throw new InvalidOperationException("RegisterClass failed: " + Marshal.GetLastWin32Error());
            }
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == Native.WM_NCHITTEST) return new IntPtr(Native.HTTRANSPARENT);
            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        public double LastEngineMs, LastRenderMs, LastPresentMs;
        private static readonly System.Diagnostics.Stopwatch PhaseWatch = new System.Diagnostics.Stopwatch();

        public void Update(double cursorX, double cursorY)
        {
            double localX = (cursorX - PhysicalBounds.X) / Scale;
            double localY = (cursorY - PhysicalBounds.Y) / Scale;

            PhaseWatch.Restart();
            Engine.OnMouse(localX, localY);
            Engine.Update();
            LastEngineMs = PhaseWatch.Elapsed.TotalMilliseconds;

            PhaseWatch.Restart();
            Renderer.Render(Engine);
            LastRenderMs = PhaseWatch.Elapsed.TotalMilliseconds;

            PhaseWatch.Restart();
            Present();
            LastPresentMs = PhaseWatch.Elapsed.TotalMilliseconds;
        }

        private void Present()
        {
            Native.UPDATELAYEREDWINDOWINFO info = new Native.UPDATELAYEREDWINDOWINFO();
            info.cbSize = Marshal.SizeOf(typeof(Native.UPDATELAYEREDWINDOWINFO));
            info.hdcSrc = hdcMem;
            info.psize = sizePtr;
            info.pptSrc = srcPtr;
            info.pblend = blendPtr;
            info.dwFlags = Native.ULW_ALPHA;
            info.prcDirty = IntPtr.Zero;
            bool ok = Native.UpdateLayeredWindowIndirect(Handle, ref info);
            if (!ok) DebugLog.WriteAlways("UpdateLayeredWindowIndirect failed err=" + Marshal.GetLastWin32Error());
        }

        public void ApplySettings(SnowSettings settings)
        {
            Engine.ApplySettings(settings);
        }

        public void Close()
        {
            live.Remove(this);
            if (Handle != IntPtr.Zero)
            {
                Native.ShowWindow(Handle, 0);
                Handle = IntPtr.Zero;
            }
            if (surface != null) DibPool.Release(surface);
            if (hdcMem != IntPtr.Zero) Native.DeleteDC(hdcMem);
            if (sizePtr != IntPtr.Zero) Marshal.FreeHGlobal(sizePtr);
            if (srcPtr != IntPtr.Zero) Marshal.FreeHGlobal(srcPtr);
            if (blendPtr != IntPtr.Zero) Marshal.FreeHGlobal(blendPtr);
        }

        public static void CloseAll()
        {
            while (live.Count > 0)
            {
                live[live.Count - 1].Close();
            }
        }
    }
}
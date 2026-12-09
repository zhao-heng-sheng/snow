using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>Snow accumulated on top of one window's top edge (in physical pixels).</summary>
    public sealed class SnowLedge
    {
        public IntPtr Hwnd;
        public int Left;
        public int Top;
        public int Right;
        public double[] Heights;   // snow thickness along the top edge, DIP, spacing = SnowEngine.SPACING

        public void Reset(int buckets)
        {
            if (Heights == null || Heights.Length != buckets)
            {
                Heights = new double[buckets];
            }
            else
            {
                Array.Clear(Heights, 0, Heights.Length);
            }
        }
    }

    /// <summary>
    /// Tracks visible top-level windows so snow can pile up on their top edges. Windows are
    /// re-enumerated a few times per second; windows that moved, resized or vanished are queued
    /// so their snow can fall off (shake effect).
    /// </summary>
    public sealed class WindowTracker
    {
        private readonly List<SnowLedge> ledges = new List<SnowLedge>();
        private readonly Dictionary<IntPtr, SnowLedge> map = new Dictionary<IntPtr, SnowLedge>();
        private readonly List<SnowLedge> shedQueue = new List<SnowLedge>();
        private readonly uint ownProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int DWMWA_CLOAKED = 14;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO info);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT value, int size);

        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        public int ShedVersion { get; private set; }

        public List<SnowLedge> Ledges { get { return ledges; } }
        public List<SnowLedge> ShedQueue { get { return shedQueue; } }

        /// <summary>Refresh the set of windows and detect movement / disappearance.</summary>
        public void Refresh()
        {
            Dictionary<IntPtr, SnowLedge> previousMap = new Dictionary<IntPtr, SnowLedge>(map);
            List<SnowLedge> previousList = new List<SnowLedge>(ledges);

            ledges.Clear();
            map.Clear();
            shedQueue.Clear();
            ShedVersion++;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                if (pid == ownProcessId) return true;

                int ex = GetWindowLong(hWnd, GWL_EXSTYLE);
                if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
                if ((ex & WS_EX_NOACTIVATE) != 0) return true;
                if ((ex & WS_EX_TRANSPARENT) != 0) return true;

                int cloaked;
                if (DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;

                RECT bounds;
                if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out bounds, Marshal.SizeOf(typeof(RECT))) != 0)
                {
                    if (!GetWindowRect(hWnd, out bounds)) return true;
                }
                int width = bounds.Right - bounds.Left;
                int height = bounds.Bottom - bounds.Top;
                if (width < 120 || height < 80) return true;
                if (bounds.Top < 0) return true;

                // Maximized or screen-flush windows behave like the desktop itself: no volume,
                // no snow cap.
                if (IsZoomed(hWnd)) return true;
                IntPtr monitor = MonitorFromWindow(hWnd, 2);
                if (monitor != IntPtr.Zero)
                {
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    if (GetMonitorInfo(monitor, ref mi) && bounds.Top <= mi.rcMonitor.Top + 2) return true;
                }

                SnowLedge ledge = new SnowLedge();
                ledge.Hwnd = hWnd;
                ledge.Left = bounds.Left;
                ledge.Top = bounds.Top;
                ledge.Right = bounds.Right;

                SnowLedge previous;
                if (previousMap.TryGetValue(hWnd, out previous))
                {
                    bool samePlace = Math.Abs(previous.Left - ledge.Left) <= 2
                                     && Math.Abs(previous.Top - ledge.Top) <= 2
                                     && Math.Abs(previous.Right - ledge.Right) <= 2;
                    if (samePlace)
                    {
                        ledge.Heights = previous.Heights;
                    }
                    else if (previous.Heights != null)
                    {
                        // The window moved or resized: its snow falls off.
                        shedQueue.Add(previous);
                    }
                }

                ledges.Add(ledge);
                map[hWnd] = ledge;
                return true;
            }, IntPtr.Zero);

            DebugLog.Write("tracker ledges=" + ledges.Count + " shed=" + shedQueue.Count);

            // Windows that disappeared: shake their snow off too.
            for (int i = 0; i < previousList.Count; i++)
            {
                SnowLedge old = previousList[i];
                if (!map.ContainsKey(old.Hwnd) && old.Heights != null)
                {
                    shedQueue.Add(old);
                }
            }
        }

        /// <summary>Collect ledges visible on the given monitor (physical coordinates), topmost first.</summary>
        public void Collect(Rectangle monitorBounds, List<SnowLedge> output)
        {
            output.Clear();
            for (int i = 0; i < ledges.Count; i++)
            {
                SnowLedge ledge = ledges[i];
                if (ledge.Top < monitorBounds.Top || ledge.Top >= monitorBounds.Bottom) continue;
                if (ledge.Right <= monitorBounds.Left || ledge.Left >= monitorBounds.Right) continue;
                output.Add(ledge);
            }
        }
    }}
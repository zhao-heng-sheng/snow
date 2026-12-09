using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Small floating control strip used only when the notification-area icon cannot be created
    /// (for example inside restricted sessions where Shell_NotifyIcon is denied). It offers the
    /// same "设置" and "退出" actions as the tray menu.
    /// </summary>
    internal sealed class ControlWindow : IDisposable
    {
        private const int Width = 300;
        private const int Height = 44;

        private readonly Action onSettings;
        private readonly Action onExit;
        private readonly float scale;
        private IntPtr hwnd;
        private bool disposed;
        private bool hoverSettings;
        private bool hoverExit;

        private static ushort classAtom;
        private static IntPtr classNamePtr;
        private static Native.WndProcDelegate procKeepAlive;
        private static readonly System.Collections.Generic.List<ControlWindow> instances = new System.Collections.Generic.List<ControlWindow>();

        public ControlWindow(uint systemDpi, Action onSettings, Action onExit)
        {
            this.onSettings = onSettings;
            this.onExit = onExit;
            scale = systemDpi / 96f;
            if (scale < 1) scale = 1;
            EnsureClass();

            int w = (int)Math.Round(Width * scale);
            int h = (int)Math.Round(Height * scale);
            int screenW = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            int screenH = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            int x = screenW - w - (int)(20 * scale);
            int y = screenH - h - (int)(80 * scale);
            hwnd = Native.CreateWindowEx(Native.WS_EX_TOPMOST | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
                (IntPtr)classAtom, IntPtr.Zero, Native.WS_POPUP, x, y, w, h,
                IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException("control window creation failed: " + Marshal.GetLastWin32Error());
            }
            instances.Add(this);
            Native.ShowWindow(hwnd, Native.SW_SHOWNOACTIVATE);
            Native.SetWindowPos(hwnd, new IntPtr(Native.HWND_TOPMOST), x, y, w, h, Native.SWP_NOACTIVATE);
        }

        private static void EnsureClass()
        {
            if (classAtom != 0) return;
            procKeepAlive = new Native.WndProcDelegate(WndProc);
            classNamePtr = Marshal.StringToHGlobalUni("SnowEffectControlWindow");
            Native.WNDCLASS wc = new Native.WNDCLASS();
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procKeepAlive);
            wc.hInstance = Native.GetModuleHandle(null);
            wc.lpszClassName = classNamePtr;
            wc.hCursor = Native.LoadCursor(IntPtr.Zero, Native.IDC_HAND);
            classAtom = Native.RegisterClass(ref wc);
            if (classAtom == 0)
            {
                throw new InvalidOperationException("control class registration failed: " + Marshal.GetLastWin32Error());
            }
        }

        private RectangleF SettingsRect()
        {
            float s = scale;
            return new RectangleF(110f * s, 10f * s, 70f * s, 24f * s);
        }

        private RectangleF ExitRect()
        {
            float s = scale;
            return new RectangleF(200f * s, 10f * s, 70f * s, 24f * s);
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            ControlWindow self = FromHandle(hWnd);
            if (self == null) return Native.DefWindowProc(hWnd, msg, wParam, lParam);

            if (msg == Native.WM_PAINT)
            {
                self.Paint(hWnd);
                return IntPtr.Zero;
            }
            if (msg == Native.WM_ERASEBKGND) return new IntPtr(1);
            if (msg == Native.WM_MOUSEMOVE || msg == Native.WM_LBUTTONUP)
            {
                int x = (short)(lParam.ToInt64() & 0xFFFF);
                int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                if (msg == Native.WM_MOUSEMOVE)
                {
                    self.UpdateHover(x, y);
                }
                else
                {
                    if (self.SettingsRect().Contains(x, y) && self.onSettings != null) self.onSettings();
                    else if (self.ExitRect().Contains(x, y) && self.onExit != null) self.onExit();
                }
                return IntPtr.Zero;
            }
            if (msg == Native.WM_CLOSE)
            {
                self.Dispose();
                return IntPtr.Zero;
            }
            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private static ControlWindow FromHandle(IntPtr hWnd)
        {
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i].hwnd == hWnd) return instances[i];
            }
            return null;
        }

        private void UpdateHover(int x, int y)
        {
            bool s = SettingsRect().Contains(x, y);
            bool e = ExitRect().Contains(x, y);
            if (s != hoverSettings || e != hoverExit)
            {
                hoverSettings = s;
                hoverExit = e;
                Native.InvalidateRect(hwnd, IntPtr.Zero, false);
            }
        }

        private void Paint(IntPtr hWnd)
        {
            Native.PAINTSTRUCT ps;
            IntPtr hdc = Native.BeginPaint(hWnd, out ps);
            try
            {
                Native.RECT client;
                Native.GetClientRect(hWnd, out client);
                int width = client.Right - client.Left;
                int height = client.Bottom - client.Top;
                float s = scale;
                using (Bitmap buffer = new Bitmap(width, height))
                {
                    using (Graphics g = Graphics.FromImage(buffer))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                        g.Clear(Color.Transparent);
                        using (GraphicsPath path = RoundedRect(new RectangleF(0, 0, width, height), 10f * s))
                        using (LinearGradientBrush bg = new LinearGradientBrush(
                            new Point(0, 0), new Point(width, height),
                            Color.FromArgb(0xF0, 0x1a, 0x1a, 0x2e), Color.FromArgb(0xF0, 0x0f, 0x34, 0x60)))
                        {
                            g.FillPath(bg, path);
                        }
                        using (Font font = new Font("Segoe UI", 11f, FontStyle.Regular, GraphicsUnit.Point))
                        using (SolidBrush white = new SolidBrush(Color.White))
                        using (SolidBrush accent = new SolidBrush(Color.FromArgb(0x4f, 0xc3, 0xf7)))
                        {
                            g.DrawString("❄ 下雪特效", font, white, 12f * s, 11f * s);
                            SizeF sz = g.MeasureString("设置", font);
                            using (SolidBrush hover = new SolidBrush(Color.FromArgb(hoverSettings ? 60 : 0, 255, 255, 255)))
                            {
                                g.FillRectangle(hover, SettingsRect());
                            }
                            g.DrawString("设置", font, accent, SettingsRect().Left, 11f * s);
                            using (SolidBrush hover = new SolidBrush(Color.FromArgb(hoverExit ? 60 : 0, 255, 255, 255)))
                            {
                                g.FillRectangle(hover, ExitRect());
                            }
                            g.DrawString("退出", font, accent, ExitRect().Left, 11f * s);
                        }
                    }
                    using (Graphics screen = Graphics.FromHdc(hdc))
                    {
                        screen.DrawImageUnscaled(buffer, 0, 0);
                    }
                }
            }
            finally
            {
                Native.EndPaint(hWnd, ref ps);
            }
        }

        private static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            instances.Remove(this);
            if (hwnd != IntPtr.Zero)
            {
                Native.DestroyWindow(hwnd);
                hwnd = IntPtr.Zero;
            }
        }
    }
}
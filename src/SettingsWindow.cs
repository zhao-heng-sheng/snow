using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Native Win32 settings window (no WinForms), painted with GDI+. Reproduces the original
    /// settings.html look: dark gradient, rounded panels, seven sliders and three buttons.
    ///
    /// v2.5: opened from the notification-area menu instead of a floating strip. The window is
    /// painted in physical pixels and uses the DPI of the monitor it lands on, so dragging it to
    /// a screen with another scaling factor keeps the same apparent size (WM_DPICHANGED). If the
    /// design height does not fit the work area it is scaled down as a whole instead of growing
    /// past the screen edge.
    /// </summary>
    internal sealed class SettingsWindow : IDisposable
    {
        private sealed class Slider
        {
            public string Label;
            public double Min;
            public double Max;
            public double Step;
            public double Value;
            public string Unit;
        }

        private const float DesignWidth = 400f;
        private const float DesignHeight = 666f;
        private const float Pad = 20f;
        private const float GroupTop = 56f;
        private const float GroupHeight = 62f;
        private const float GroupGap = 9f;
        private const float ToggleTop = 548f;
        private const float ToggleHeight = 40f;
        private const float ButtonTop = 604f;
        private const float ButtonHeight = 40f;

        private const int SliderCount = 7;
        private const string ToggleLabel = "两端积雪滑落";

        private readonly List<Slider> sliders = new List<Slider>();
        private bool ledgeSpill;
        private readonly Action<SnowSettings> applied;
        private readonly Action closed;
        private readonly Action exit;
        private readonly Action openFestive;
        private IntPtr hwnd;
        private int dragIndex = -1;
        private int hoverButton = -1;
        private bool disposed;
        private float scale = 1f;
        private uint dpi = 96;

        private static ushort classAtom;
        private static IntPtr classNamePtr;
        private static Native.WndProcDelegate procKeepAlive;
        private static readonly List<SettingsWindow> instances = new List<SettingsWindow>();

        public SettingsWindow(SnowSettings current, Action<SnowSettings> applied, Action closed, Action exit, Action openFestive = null)
        {
            this.applied = applied;
            this.closed = closed;
            this.exit = exit;
            this.openFestive = openFestive;

            Slider s0 = new Slider(); s0.Label = "雪花大小"; s0.Min = 2; s0.Max = 20; s0.Step = 1; s0.Value = current.Size; s0.Unit = " px"; sliders.Add(s0);
            Slider s1 = new Slider(); s1.Label = "雪花密度"; s1.Min = 100; s1.Max = 800; s1.Step = 50; s1.Value = current.Quantity; sliders.Add(s1);
            Slider s2 = new Slider(); s2.Label = "下落速度"; s2.Min = 1; s2.Max = 5; s2.Step = 1; s2.Value = current.Speed; sliders.Add(s2);
            Slider s3 = new Slider(); s3.Label = "积雪深度"; s3.Min = 0; s3.Max = 100; s3.Step = 5; s3.Value = current.DepthPercent; s3.Unit = "%"; sliders.Add(s3);
            Slider s4 = new Slider(); s4.Label = "积雪累计速度"; s4.Min = 0.05; s4.Max = 1; s4.Step = 0.05; s4.Value = current.AccumulationSpeed; sliders.Add(s4);
            Slider s5 = new Slider(); s5.Label = "融化速度"; s5.Min = 0.5; s5.Max = 10; s5.Step = 0.5; s5.Value = current.MeltSpeed; sliders.Add(s5);
            Slider s6 = new Slider(); s6.Label = "融化范围"; s6.Min = 20; s6.Max = 200; s6.Step = 10; s6.Value = current.MeltRadius; s6.Unit = " px"; sliders.Add(s6);

            ledgeSpill = current.LedgeSpill;

            EnsureClass();
            CreateWindow();
        }

        public IntPtr Handle { get { return hwnd; } }

        private static void EnsureClass()
        {
            if (classAtom != 0) return;
            // Per monitor v2 for the UI thread: the settings window must paint in physical pixels
            // and follow the scaling of the screen it is dragged onto.
            try
            {
                Native.SetThreadDpiAwarenessContext(new IntPtr(-4));
            }
            catch (Exception)
            {
            }
            procKeepAlive = new Native.WndProcDelegate(WndProc);
            classNamePtr = Marshal.StringToHGlobalUni("SnowEffectSettingsWindow");
            Native.WNDCLASS wc = new Native.WNDCLASS();
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procKeepAlive);
            wc.hInstance = Native.GetModuleHandle(null);
            wc.lpszClassName = classNamePtr;
            wc.hCursor = Native.LoadCursor(IntPtr.Zero, Native.IDC_ARROW);
            wc.hbrBackground = IntPtr.Zero;
            classAtom = Native.RegisterClass(ref wc);
            if (classAtom == 0)
            {
                throw new InvalidOperationException("settings class registration failed: " + Marshal.GetLastWin32Error());
            }
        }

        /// <summary>Work area and effective DPI of the monitor under the cursor.</summary>
        private static void ReadTargetMonitor(out Native.RECT work, out uint monitorDpi, out int originX, out int originY)
        {
            Native.POINT pt;
            if (!Native.GetCursorPos(out pt))
            {
                pt.X = 0;
                pt.Y = 0;
            }
            originX = pt.X;
            originY = pt.Y;
            work = new Native.RECT();
            work.Right = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            work.Bottom = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            monitorDpi = 96;
            try
            {
                IntPtr mon = Native.MonitorFromPoint(pt, 2);
                if (mon != IntPtr.Zero)
                {
                    Native.MONITORINFO mi = new Native.MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                    if (Native.GetMonitorInfo(mon, ref mi)) work = mi.rcWork;
                    uint dx = 96, dy = 96;
                    if (Native.GetDpiForMonitor(mon, 0, out dx, out dy) == 0 && dx >= 48) monitorDpi = dx;
                }
            }
            catch (Exception)
            {
            }
            if (monitorDpi < 48) monitorDpi = 96;
        }

        private void UpdateScale(Native.RECT work, uint monitorDpi)
        {
            dpi = monitorDpi < 48 ? 96u : monitorDpi;
            float dpiScale = dpi / 96f;
            if (dpiScale < 1f) dpiScale = 1f;

            // Fit the whole design into the work area instead of letting a high DPI screen cut it.
            float availW = work.Right - work.Left;
            float availH = work.Bottom - work.Top;
            float fit = 1f;
            if (availW > 200f)
            {
                float fw = (availW - 40f) / (DesignWidth * dpiScale);
                if (fw < fit) fit = fw;
            }
            if (availH > 200f)
            {
                float fh = (availH - 80f) / (DesignHeight * dpiScale);
                if (fh < fit) fit = fh;
            }
            if (fit > 1f) fit = 1f;
            if (fit < 0.45f) fit = 0.45f;
            scale = dpiScale * fit;
        }

        private void CreateWindow()
        {
            Native.RECT work;
            uint monitorDpi;
            int cursorX, cursorY;
            ReadTargetMonitor(out work, out monitorDpi, out cursorX, out cursorY);
            UpdateScale(work, monitorDpi);

            int style = Native.WS_OVERLAPPED | Native.WS_CAPTION | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX;
            int width = (int)Math.Round(DesignWidth * scale);
            int height = (int)Math.Round(DesignHeight * scale);
            Native.RECT rect = new Native.RECT();
            rect.Right = width;
            rect.Bottom = height;
            Native.AdjustWindowRectEx(ref rect, style, false, 0);
            int winW = rect.Right - rect.Left;
            int winH = rect.Bottom - rect.Top;

            int x = work.Left + ((work.Right - work.Left) - winW) / 2;
            int y = work.Top + ((work.Bottom - work.Top) - winH) / 2;
            if (x < work.Left) x = work.Left;
            if (y < work.Top) y = work.Top;

            hwnd = Native.CreateWindowEx(0, (IntPtr)classAtom, IntPtr.Zero, style, x, y, winW, winH,
                IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException("settings window creation failed: " + Marshal.GetLastWin32Error());
            }
            Native.SetWindowText(hwnd, "下雪特效设置");
            instances.Add(this);
            Native.ShowWindow(hwnd, 5);
            Native.SetForegroundWindow(hwnd);
            DebugLog.Write("settings window hwnd=" + hwnd + " scale=" + scale + " dpi=" + dpi +
                " work=" + work.Left + "," + work.Top + "," + work.Right + "," + work.Bottom);
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == Native.WM_PAINT)
            {
                SettingsWindow self = FromHandle(hWnd);
                if (self != null) self.Paint(hWnd);
                return IntPtr.Zero;
            }
            if (msg == Native.WM_ERASEBKGND)
            {
                return new IntPtr(1);
            }
            if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_MOUSEMOVE || msg == Native.WM_LBUTTONUP)
            {
                SettingsWindow self = FromHandle(hWnd);
                if (self != null)
                {
                    int x = (short)(lParam.ToInt64() & 0xFFFF);
                    int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
                    if (msg == Native.WM_LBUTTONDOWN) self.OnMouseDown(x, y);
                    else if (msg == Native.WM_MOUSEMOVE) self.OnMouseMove(x, y);
                    else self.OnMouseUp(x, y);
                }
                return IntPtr.Zero;
            }
            if (msg == Native.WM_DPICHANGED)
            {
                SettingsWindow self = FromHandle(hWnd);
                if (self != null)
                {
                    uint newDpi = (uint)(wParam.ToInt64() & 0xFFFF);
                    Native.RECT work;
                    uint monitorDpi;
                    int cx, cy;
                    ReadTargetMonitor(out work, out monitorDpi, out cx, out cy);
                    self.UpdateScale(work, newDpi);
                    Native.RECT target = (Native.RECT)Marshal.PtrToStructure(lParam, typeof(Native.RECT));
                    if (work.Right <= work.Left) target = new Native.RECT();
                    int style = Native.WS_OVERLAPPED | Native.WS_CAPTION | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX;
                    Native.RECT client = new Native.RECT();
                    client.Right = (int)Math.Round(DesignWidth * self.scale);
                    client.Bottom = (int)Math.Round(DesignHeight * self.scale);
                    Native.AdjustWindowRectEx(ref client, style, false, 0);
                    int w = client.Right - client.Left;
                    int h = client.Bottom - client.Top;
                    Native.SetWindowPos(hWnd, IntPtr.Zero, target.Left, target.Top, w, h, Native.SWP_NOZORDER);
                    Native.InvalidateRect(hWnd, IntPtr.Zero, false);
                    DebugLog.Write("settings dpi changed -> " + newDpi + " scale=" + self.scale);
                }
                return IntPtr.Zero;
            }
            if (msg == Native.WM_CLOSE)
            {
                Native.DestroyWindow(hWnd);
                return IntPtr.Zero;
            }
            if (msg == Native.WM_DESTROY)
            {
                SettingsWindow self = FromHandle(hWnd);
                if (self != null) self.Dispose();
                return IntPtr.Zero;
            }
            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private static SettingsWindow FromHandle(IntPtr hWnd)
        {
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i].hwnd == hWnd) return instances[i];
            }
            return null;
        }

        private RectangleF GroupRect(int index)
        {
            float s = scale;
            float y = GroupTop + index * (GroupHeight + GroupGap);
            return new RectangleF(Pad * s, y * s, (DesignWidth - Pad * 2) * s, GroupHeight * s);
        }

        private RectangleF TrackRect(int index)
        {
            float s = scale;
            RectangleF g = GroupRect(index);
            float left = g.Left + 16f * s;
            float right = g.Right - 16f * s;
            float y = g.Top + 38f * s;
            return new RectangleF(left, y, right - left, 8f * s);
        }

        private RectangleF ToggleRect()
        {
            float s = scale;
            return new RectangleF(Pad * s, ToggleTop * s, (DesignWidth - Pad * 2) * s, ToggleHeight * s);
        }

        /// <summary>Track of the switch inside the toggle row; the knob sits at one end of it.</summary>
        private RectangleF SwitchRect()
        {
            float s = scale;
            RectangleF t = ToggleRect();
            float w = 46f * s;
            float h = 22f * s;
            return new RectangleF(t.Right - 16f * s - w, t.Top + (t.Height - h) / 2f, w, h);
        }

        private RectangleF ResetRect()
        {
            float s = scale;
            return new RectangleF(Pad * s, ButtonTop * s, 78f * s, ButtonHeight * s);
        }

        private RectangleF ExitRect()
        {
            float s = scale;
            return new RectangleF((Pad + 86f) * s, ButtonTop * s, 78f * s, ButtonHeight * s);
        }

        private RectangleF FestiveRect()
        {
            float s = scale;
            return new RectangleF((Pad + 172f) * s, ButtonTop * s, 78f * s, ButtonHeight * s);
        }

        private RectangleF ApplyRect()
        {
            float s = scale;
            return new RectangleF((DesignWidth - Pad - 102f) * s, ButtonTop * s, 102f * s, ButtonHeight * s);
        }

        private static double ValueFromX(Slider slider, RectangleF track, float x)
        {
            double t = (x - track.Left) / track.Width;
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            double v = slider.Min + t * (slider.Max - slider.Min);
            double steps = Math.Round((v - slider.Min) / slider.Step);
            v = slider.Min + steps * slider.Step;
            if (v < slider.Min) v = slider.Min;
            if (v > slider.Max) v = slider.Max;
            return v;
        }

        private static float XFromValue(Slider slider, RectangleF track)
        {
            double t = (slider.Value - slider.Min) / (slider.Max - slider.Min);
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return (float)(track.Left + t * track.Width);
        }

        private static string FormatValue(Slider slider)
        {
            string text = slider.Step >= 1 ? ((int)Math.Round(slider.Value)).ToString() : slider.Value.ToString("0.##");
            if (slider.Unit != null) text += slider.Unit;
            return text;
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
                if (width <= 0 || height <= 0) return;

                using (Bitmap buffer = new Bitmap(width, height))
                {
                    using (Graphics g = Graphics.FromImage(buffer))
                    {
                        Render(g, width, height);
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

        private void Render(Graphics g, int width, int height)
        {
            float s = scale;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle full = new Rectangle(0, 0, width, height);
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Point(0, 0), new Point(full.Width, full.Height),
                Color.FromArgb(0x1a, 0x1a, 0x2e), Color.FromArgb(0x0f, 0x34, 0x60)))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = new Color[] { Color.FromArgb(0x1a, 0x1a, 0x2e), Color.FromArgb(0x16, 0x21, 0x3e), Color.FromArgb(0x0f, 0x34, 0x60) };
                blend.Positions = new float[] { 0f, 0.5f, 1f };
                bg.InterpolationColors = blend;
                g.FillRectangle(bg, full);
            }

            // Pixel units on purpose: sizes are already multiplied by the layout scale, and
            // Graphics.FromImage reports the monitor DPI, so Point units would apply the
            // display scaling a second time and let labels collide with their sliders.
            using (Font titleFont = new Font("Segoe UI", 21.33f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font labelFont = new Font("Segoe UI", 14.67f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font valueFont = new Font("Segoe UI", 15.33f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font buttonFont = new Font("Segoe UI", 14f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush white = new SolidBrush(Color.White))
            using (SolidBrush valueBrush = new SolidBrush(Color.FromArgb(0x4f, 0xc3, 0xf7)))
            using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(51, 255, 255, 255)))
            using (SolidBrush thumbBrush = new SolidBrush(Color.White))
            using (SolidBrush offKnobBrush = new SolidBrush(Color.FromArgb(190, 255, 255, 255)))
            using (SolidBrush panelBrush = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            using (Pen borderPen = new Pen(Color.FromArgb(51, 255, 255, 255)))
            {
                string title = "下雪特效设置";
                SizeF titleSize = g.MeasureString(title, titleFont);
                g.DrawString(title, titleFont, white, (width - titleSize.Width) / 2f, 12f * s);

                for (int i = 0; i < sliders.Count; i++)
                {
                    Slider slider = sliders[i];
                    RectangleF gr = GroupRect(i);
                    float radius = 12f * s;
                    using (GraphicsPath path = RoundedRect(gr, radius))
                    {
                        g.FillPath(panelBrush, path);
                        g.DrawPath(borderPen, path);
                    }

                    g.DrawString(slider.Label, labelFont, white, gr.Left + 16f * s, gr.Top + 9f * s);

                    RectangleF tr = TrackRect(i);
                    using (GraphicsPath trackPath = RoundedRect(tr, tr.Height / 2f))
                    {
                        g.FillPath(trackBrush, trackPath);
                    }

                    float thumbX = XFromValue(slider, tr);
                    float thumbY = tr.Top + tr.Height / 2f;
                    float thumbR = 9f * s;
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                    {
                        g.FillEllipse(glow, thumbX - thumbR - 3f * s, thumbY - thumbR - 3f * s, (thumbR + 3f * s) * 2, (thumbR + 3f * s) * 2);
                    }
                    g.FillEllipse(thumbBrush, thumbX - thumbR, thumbY - thumbR, thumbR * 2, thumbR * 2);

                    string value = FormatValue(slider);
                    SizeF vs = g.MeasureString(value, valueFont);
                    g.DrawString(value, valueFont, valueBrush, gr.Right - 16f * s - vs.Width, gr.Top + 8f * s);
                }

                RectangleF toggle = ToggleRect();
                using (GraphicsPath tp = RoundedRect(toggle, 12f * s))
                {
                    g.FillPath(panelBrush, tp);
                    g.DrawPath(borderPen, tp);
                }
                g.DrawString(ToggleLabel, labelFont, white, toggle.Left + 16f * s, toggle.Top + 11f * s);

                RectangleF sw = SwitchRect();
                using (GraphicsPath sp = RoundedRect(sw, sw.Height / 2f))
                {
                    if (ledgeSpill)
                    {
                        using (LinearGradientBrush on = new LinearGradientBrush(
                            new Point((int)sw.Left, (int)sw.Top), new Point((int)sw.Right, (int)sw.Bottom),
                            Color.FromArgb(0x4f, 0xc3, 0xf7), Color.FromArgb(0x29, 0xb6, 0xf6)))
                        {
                            g.FillPath(on, sp);
                        }
                    }
                    else
                    {
                        g.FillPath(trackBrush, sp);
                        g.DrawPath(borderPen, sp);
                    }
                }
                float knobR = 8f * s;
                float knobX = ledgeSpill ? sw.Right - knobR - 3f * s : sw.Left + knobR + 3f * s;
                float knobY = sw.Top + sw.Height / 2f;
                g.FillEllipse(ledgeSpill ? thumbBrush : offKnobBrush, knobX - knobR, knobY - knobR, knobR * 2, knobR * 2);

                RectangleF reset = ResetRect();
                using (GraphicsPath rp = RoundedRect(reset, 8f * s))
                {
                    int alpha = hoverButton == 0 ? 77 : 51;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                    {
                        g.FillPath(b, rp);
                    }
                }
                DrawCenteredText(g, "重置", buttonFont, white, reset);

                RectangleF quit = ExitRect();
                using (GraphicsPath qp = RoundedRect(quit, 8f * s))
                {
                    int alpha = hoverButton == 1 ? 96 : 51;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                    {
                        g.FillPath(b, qp);
                    }
                }
                DrawCenteredText(g, "退出程序", buttonFont, white, quit);

                RectangleF fun = FestiveRect();
                using (GraphicsPath fp = RoundedRect(fun, 8f * s))
                {
                    int alpha = hoverButton == 2 ? 110 : 72;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 255, 190, 110)))
                    {
                        g.FillPath(b, fp);
                    }
                }
                DrawCenteredText(g, "雪夜童话", buttonFont, white, fun);

                RectangleF apply = ApplyRect();
                using (GraphicsPath ap = RoundedRect(apply, 8f * s))
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new Point((int)apply.Left, (int)apply.Top), new Point((int)apply.Right, (int)apply.Bottom),
                    Color.FromArgb(0x4f, 0xc3, 0xf7), Color.FromArgb(0x29, 0xb6, 0xf6)))
                {
                    g.FillPath(b, ap);
                }
                DrawCenteredText(g, "应用", buttonFont, white, apply);
            }
        }

        private static void DrawCenteredText(Graphics g, string text, Font font, Brush brush, RectangleF rect)
        {
            SizeF size = g.MeasureString(text, font);
            g.DrawString(text, font, brush, rect.Left + (rect.Width - size.Width) / 2f, rect.Top + (rect.Height - size.Height) / 2f);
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

        private void OnMouseDown(int x, int y)
        {
            // Verbose only: a click that misses every control is otherwise invisible, and the
            // toggle row is the one control whose hit box is not a slider track.
            DebugLog.Write("settings click x=" + x + " y=" + y + " scale=" + scale +
                " toggle=" + ToggleRect() + " inToggle=" + ToggleRect().Contains(x, y));
            for (int i = 0; i < sliders.Count; i++)
            {
                RectangleF tr = TrackRect(i);
                RectangleF hit = new RectangleF(tr.Left - 12f * scale, tr.Top - 16f * scale, tr.Width + 24f * scale, tr.Height + 32f * scale);
                if (hit.Contains(x, y))
                {
                    dragIndex = i;
                    sliders[i].Value = ValueFromX(sliders[i], tr, x);
                    Native.SetCapture(hwnd);
                    Native.InvalidateRect(hwnd, IntPtr.Zero, false);
                    return;
                }
            }
            if (ToggleRect().Contains(x, y))
            {
                ledgeSpill = !ledgeSpill;
                Native.InvalidateRect(hwnd, IntPtr.Zero, false);
                ApplySettings();
                return;
            }
            if (ResetRect().Contains(x, y))
            {
                ResetSettings();
                return;
            }
            if (ExitRect().Contains(x, y))
            {
                if (exit != null) exit();
                return;
            }
            if (FestiveRect().Contains(x, y))
            {
                if (openFestive != null) openFestive();
                return;
            }
            if (ApplyRect().Contains(x, y))
            {
                ApplySettings();
            }
        }

        private void OnMouseMove(int x, int y)
        {
            bool repaint = false;
            if (dragIndex >= 0)
            {
                Slider slider = sliders[dragIndex];
                slider.Value = ValueFromX(slider, TrackRect(dragIndex), x);
                repaint = true;
            }
            int hb = -1;
            if (ResetRect().Contains(x, y)) hb = 0;
            else if (ExitRect().Contains(x, y)) hb = 1;
            else if (FestiveRect().Contains(x, y)) hb = 2;
            else if (ApplyRect().Contains(x, y)) hb = 3;
            else if (ToggleRect().Contains(x, y)) hb = 4;
            if (hb != hoverButton)
            {
                hoverButton = hb;
                Native.SetCursor(Native.LoadCursor(IntPtr.Zero, hb >= 0 ? Native.IDC_HAND : Native.IDC_ARROW));
                repaint = true;
            }
            if (repaint) Native.InvalidateRect(hwnd, IntPtr.Zero, false);
        }

        private void OnMouseUp(int x, int y)
        {
            if (dragIndex >= 0)
            {
                dragIndex = -1;
                Native.ReleaseCapture();
                Native.InvalidateRect(hwnd, IntPtr.Zero, false);
                // Live apply: the sliders are tuned while the snow keeps running.
                ApplySettings();
            }
        }

        private void ResetSettings()
        {
            SnowSettings d = SnowSettings.Default();
            sliders[0].Value = d.Size;
            sliders[1].Value = d.Quantity;
            sliders[2].Value = d.Speed;
            sliders[3].Value = d.DepthPercent;
            sliders[4].Value = d.AccumulationSpeed;
            sliders[5].Value = d.MeltSpeed;
            sliders[6].Value = d.MeltRadius;
            ledgeSpill = d.LedgeSpill;
            Native.InvalidateRect(hwnd, IntPtr.Zero, false);
            ApplySettings();
        }

        private void ApplySettings()
        {
            SnowSettings s = new SnowSettings();
            s.Size = (int)Math.Round(sliders[0].Value);
            s.Quantity = (int)Math.Round(sliders[1].Value);
            s.Speed = (int)Math.Round(sliders[2].Value);
            s.DepthPercent = (int)Math.Round(sliders[3].Value);
            s.AccumulationSpeed = sliders[4].Value;
            s.MeltSpeed = sliders[5].Value;
            s.MeltRadius = sliders[6].Value;
            s.LedgeSpill = ledgeSpill;
            if (applied != null) applied(s);
        }

        public void Focus()
        {
            if (hwnd != IntPtr.Zero)
            {
                Native.SetForegroundWindow(hwnd);
                Native.InvalidateRect(hwnd, IntPtr.Zero, false);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            instances.Remove(this);
            hwnd = IntPtr.Zero;
            if (closed != null) closed();
        }
    }
}

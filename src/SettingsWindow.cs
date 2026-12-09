using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Native Win32 settings window (no WinForms), painted with GDI+. Reproduces the original
    /// settings.html look: dark gradient, rounded panels, five sliders and two buttons.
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
        private const float DesignHeight = 500f;
        private const float Pad = 20f;
        private const float GroupTop = 58f;
        private const float GroupHeight = 62f;
        private const float GroupGap = 10f;
        private const float ButtonTop = 430f;
        private const float ButtonHeight = 40f;

        private readonly List<Slider> sliders = new List<Slider>();
        private readonly float scale;
        private readonly Action<SnowSettings> applied;
        private readonly Action closed;
        private IntPtr hwnd;
        private int dragIndex = -1;
        private bool hoverReset;
        private bool hoverApply;
        private bool disposed;

        private static ushort classAtom;
        private static IntPtr classNamePtr;
        private static Native.WndProcDelegate procKeepAlive;
        private static readonly List<SettingsWindow> instances = new List<SettingsWindow>();

        public SettingsWindow(SnowSettings current, uint systemDpi, Action<SnowSettings> applied, Action closed)
        {
            this.applied = applied;
            this.closed = closed;
            scale = systemDpi / 96f;
            if (scale < 1) scale = 1;

            Slider s1 = new Slider(); s1.Label = "雪花大小"; s1.Min = 2; s1.Max = 20; s1.Step = 1; s1.Value = current.Size; s1.Unit = "px"; sliders.Add(s1);
            Slider s2 = new Slider(); s2.Label = "雪花数量"; s2.Min = 50; s2.Max = 500; s2.Step = 1; s2.Value = current.Quantity; sliders.Add(s2);
            Slider s3 = new Slider(); s3.Label = "下落速度"; s3.Min = 1; s3.Max = 5; s3.Step = 1; s3.Value = current.Speed; sliders.Add(s3);
            Slider s4 = new Slider(); s4.Label = "积雪高度"; s4.Min = 0; s4.Max = 3000; s4.Step = 1; s4.Value = current.Accumulation; s4.Unit = "px"; sliders.Add(s4);
            Slider s5 = new Slider(); s5.Label = "积雪累计速度"; s5.Min = 0.05; s5.Max = 1; s5.Step = 0.05; s5.Value = current.AccumulationSpeed; sliders.Add(s5);

            EnsureClass();
            CreateWindow();
        }

        public IntPtr Handle { get { return hwnd; } }

        private static void EnsureClass()
        {
            if (classAtom != 0) return;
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

        private void CreateWindow()
        {
            int style = Native.WS_OVERLAPPED | Native.WS_CAPTION | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX;
            int width = (int)Math.Round(DesignWidth * scale);
            int height = (int)Math.Round(DesignHeight * scale);
            Native.RECT rect = new Native.RECT();
            rect.Right = width;
            rect.Bottom = height;
            Native.AdjustWindowRectEx(ref rect, style, false, 0);
            int winW = rect.Right - rect.Left;
            int winH = rect.Bottom - rect.Top;

            int screenW = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            int screenH = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            int x = (screenW - winW) / 2;
            int y = (screenH - winH) / 2;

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
            DebugLog.Write("settings window hwnd=" + hwnd + " scale=" + scale);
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
            float left = g.Left + 14f * s;
            float right = g.Right - 14f * s;
            float y = g.Top + 36f * s;
            return new RectangleF(left, y, right - left, 8f * s);
        }

        private RectangleF ResetRect()
        {
            float s = scale;
            return new RectangleF(Pad * s, ButtonTop * s, 170f * s, ButtonHeight * s);
        }

        private RectangleF ApplyRect()
        {
            float s = scale;
            return new RectangleF((DesignWidth - Pad - 170f) * s, ButtonTop * s, 170f * s, ButtonHeight * s);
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

            using (Font titleFont = new Font("Segoe UI", 17f * s, FontStyle.Bold, GraphicsUnit.Point))
            using (Font labelFont = new Font("Segoe UI", 11.5f * s, FontStyle.Regular, GraphicsUnit.Point))
            using (Font valueFont = new Font("Segoe UI", 12.5f * s, FontStyle.Bold, GraphicsUnit.Point))
            using (Font buttonFont = new Font("Segoe UI", 11.5f * s, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush white = new SolidBrush(Color.White))
            using (SolidBrush valueBrush = new SolidBrush(Color.FromArgb(0x4f, 0xc3, 0xf7)))
            using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(51, 255, 255, 255)))
            using (SolidBrush thumbBrush = new SolidBrush(Color.White))
            using (SolidBrush panelBrush = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            using (Pen borderPen = new Pen(Color.FromArgb(51, 255, 255, 255)))
            {
                string title = "❄ 下雪特效设置 ❄";
                SizeF titleSize = g.MeasureString(title, titleFont);
                g.DrawString(title, titleFont, white, (width - titleSize.Width) / 2f, 10f * s);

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

                    g.DrawString(slider.Label, labelFont, white, gr.Left + 14f * s, gr.Top + 8f * s);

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
                    g.DrawString(value, valueFont, valueBrush, gr.Right - 14f * s - vs.Width, gr.Top + 6f * s);
                }

                RectangleF reset = ResetRect();
                using (GraphicsPath rp = RoundedRect(reset, 8f * s))
                {
                    int alpha = hoverReset ? 77 : 51;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                    {
                        g.FillPath(b, rp);
                    }
                }
                DrawCenteredText(g, "重置", buttonFont, white, reset);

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
            for (int i = 0; i < sliders.Count; i++)
            {
                RectangleF tr = TrackRect(i);
                RectangleF hit = new RectangleF(tr.Left - 10f * scale, tr.Top - 14f * scale, tr.Width + 20f * scale, tr.Height + 28f * scale);
                if (hit.Contains(x, y))
                {
                    dragIndex = i;
                    sliders[i].Value = ValueFromX(sliders[i], tr, x);
                    Native.SetCapture(hwnd);
                    Native.InvalidateRect(hwnd, IntPtr.Zero, false);
                    return;
                }
            }
            if (ResetRect().Contains(x, y))
            {
                ResetSettings();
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
            bool hReset = ResetRect().Contains(x, y);
            bool hApply = ApplyRect().Contains(x, y);
            if (hReset != hoverReset || hApply != hoverApply)
            {
                hoverReset = hReset;
                hoverApply = hApply;
                Native.SetCursor(Native.LoadCursor(IntPtr.Zero, (hReset || hApply) ? Native.IDC_HAND : Native.IDC_ARROW));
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
            }
        }

        private void ResetSettings()
        {
            SnowSettings d = SnowSettings.Default();
            sliders[0].Value = d.Size;
            sliders[1].Value = d.Quantity;
            sliders[2].Value = d.Speed;
            sliders[3].Value = d.Accumulation;
            sliders[4].Value = d.AccumulationSpeed;
            Native.InvalidateRect(hwnd, IntPtr.Zero, false);
            ApplySettings();
        }

        private void ApplySettings()
        {
            SnowSettings s = new SnowSettings();
            s.Size = (int)Math.Round(sliders[0].Value);
            s.Quantity = (int)Math.Round(sliders[1].Value);
            s.Speed = (int)Math.Round(sliders[2].Value);
            s.Accumulation = (int)Math.Round(sliders[3].Value);
            s.AccumulationSpeed = sliders[4].Value;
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
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>雪夜童话控制台：全部自绘、按显示器缩放，即点即生效并自动保存。</summary>
    internal sealed class FestiveWindow : IDisposable
    {
        private sealed class Knob
        {
            public string Label;
            public double Min, Max, Step;
            public Func<FestiveSettings, double> Get;
            public Action<FestiveSettings, double> Set;
            public Func<double, string> Format;
        }

        private const float DesignWidth = 640f;
        private const float DesignHeight = 916f;
        private const float Pad = 20f;
        private const float ContentWidth = 600f;

        private static readonly string[] ToggleLabels = {
            "窗顶积雪", "任务栏积雪", "滚雪球玩法", "礼物与惊喜", "雪地小脚印", "圣诞伙伴",
            "圣诞树", "顶部彩灯串", "铲雪车", "雪满自动出车", "驯鹿雪橇", "圣诞老人同行",
            "银铃音效", "圣诞八音盒", "随机播放", "极光天幕", "雪夜烟花", "流星许愿"
        };
        private static readonly string[] ThemeLabels = { "圣诞树布置", "彩灯配色", "铲雪车涂装" };
        private static readonly string[][] ThemeValues = {
            new string[] { "两侧双树", "三树迎宾", "五树成林" },
            new string[] { "经典彩灯", "暖金烛光", "冰晶蓝白", "糖果粉绿" },
            new string[] { "经典黄", "圣诞红", "姜饼糖", "冰晶雪" }
        };
        private static readonly string[] BuddyNames = { "小狗", "企鹅", "小驯鹿", "姜饼人", "北极熊", "小精灵" };

        private readonly List<Knob> knobs = new List<Knob>();
        private FestiveSettings draft;
        private readonly Action<FestiveSettings> applied;
        private readonly Action closed;
        private readonly Action exit;
        private IntPtr hwnd;
        private int dragIndex = -1;
        private string hover = "";
        private bool disposed;
        private float scale = 1f;
        private uint dpi = 96;

        private static ushort classAtom;
        private static IntPtr classNamePtr;
        private static Native.WndProcDelegate procKeepAlive;
        private static readonly List<FestiveWindow> instances = new List<FestiveWindow>();

        public FestiveWindow(FestiveSettings current, Action<FestiveSettings> applied, Action closed, Action exit)
        {
            draft = current != null ? current.Clone() : new FestiveSettings();
            draft.Normalize();
            this.applied = applied;
            this.closed = closed;
            this.exit = exit;

            AddKnob("风的方向", -1, 1, 0.1, s => s.WindBias, (s, v) => s.WindBias = v,
                v => v < -0.049 ? "左风 " + Math.Abs(v).ToString("0.0", CultureInfo.InvariantCulture) : (v > 0.049 ? "右风 " + v.ToString("0.0", CultureInfo.InvariantCulture) : "无风"));
            AddKnob("彩灯呼吸 / 闪烁", 0, 1, 0.05, s => s.GarlandTwinkle, (s, v) => s.GarlandTwinkle = v,
                v => Math.Round(v * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
            AddKnob("铲雪车速度", 0.5, 2.2, 0.1, s => s.PlowSpeed, (s, v) => s.PlowSpeed = v,
                v => v.ToString("0.0", CultureInfo.InvariantCulture) + "×");
            AddKnob("铲雪车定时", 0, 300, 10, s => s.PlowInterval, (s, v) => s.PlowInterval = v,
                v => v < 1 ? "仅雪满 / 手动" : Math.Round(v).ToString("0", CultureInfo.InvariantCulture) + " 秒");
            AddKnob("驯鹿巡游间隔", 20, 300, 10, s => s.ReindeerInterval, (s, v) => s.ReindeerInterval = v,
                v => Math.Round(v).ToString("0", CultureInfo.InvariantCulture) + " 秒");
            AddKnob("八音盒音量", 0, 100, 5, s => s.MusicVolume, (s, v) => s.MusicVolume = (int)Math.Round(v),
                v => Math.Round(v).ToString("0", CultureInfo.InvariantCulture) + "%");
            AddKnob("木屋屏保等待", 0, 600, 30, s => s.ScreensaverIdleSeconds, (s, v) => s.ScreensaverIdleSeconds = v,
                v => v < 1 ? "不自动" : Math.Round(v).ToString("0", CultureInfo.InvariantCulture) + " 秒");

            EnsureClass();
            CreateWindow();
        }

        private void AddKnob(string label, double min, double max, double step, Func<FestiveSettings, double> get, Action<FestiveSettings, double> set, Func<double, string> format)
        {
            Knob k = new Knob();
            k.Label = label; k.Min = min; k.Max = max; k.Step = step; k.Get = get; k.Set = set; k.Format = format;
            knobs.Add(k);
        }

        public IntPtr Handle { get { return hwnd; } }

        private static void EnsureClass()
        {
            if (classAtom != 0) return;
            try { Native.SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch (Exception) { }
            procKeepAlive = new Native.WndProcDelegate(WndProc);
            classNamePtr = Marshal.StringToHGlobalUni("SnowEffectFestiveWindow");
            Native.WNDCLASS wc = new Native.WNDCLASS();
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procKeepAlive);
            wc.hInstance = Native.GetModuleHandle(null);
            wc.lpszClassName = classNamePtr;
            wc.hCursor = Native.LoadCursor(IntPtr.Zero, Native.IDC_ARROW);
            wc.hbrBackground = IntPtr.Zero;
            classAtom = Native.RegisterClass(ref wc);
            if (classAtom == 0) throw new InvalidOperationException("festive class registration failed: " + Marshal.GetLastWin32Error());
        }

        private static void ReadTargetMonitor(out Native.RECT work, out uint monitorDpi)
        {
            Native.POINT pt;
            if (!Native.GetCursorPos(out pt)) { pt.X = 0; pt.Y = 0; }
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
            catch (Exception) { }
            if (monitorDpi < 48) monitorDpi = 96;
        }

        private void UpdateScale(Native.RECT work, uint monitorDpi)
        {
            dpi = monitorDpi < 48 ? 96u : monitorDpi;
            float dpiScale = dpi / 96f;
            if (dpiScale < 1f) dpiScale = 1f;
            float availW = Math.Max(1, work.Right - work.Left);
            float availH = Math.Max(1, work.Bottom - work.Top);
            float fit = 1f;
            float fw = (availW - 40f) / (DesignWidth * dpiScale);
            if (fw < fit) fit = fw;
            float fh = (availH - 64f) / (DesignHeight * dpiScale);
            if (fh < fit) fit = fh;
            if (fit > 1f) fit = 1f;
            if (fit < 0.42f) fit = 0.42f;
            scale = dpiScale * fit;
        }

        private void CreateWindow()
        {
            Native.RECT work;
            uint monitorDpi;
            ReadTargetMonitor(out work, out monitorDpi);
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
            if (hwnd == IntPtr.Zero) throw new InvalidOperationException("festive window creation failed: " + Marshal.GetLastWin32Error());
            Native.SetWindowText(hwnd, "雪夜童话 · 桌面乐园");
            instances.Add(this);
            Native.ShowWindow(hwnd, 5);
            Native.SetForegroundWindow(hwnd);
            DebugLog.Write("festive window hwnd=" + hwnd + " scale=" + scale + " dpi=" + dpi);
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == Native.WM_PAINT)
            {
                FestiveWindow self = FromHandle(hWnd);
                if (self != null) self.Paint(hWnd);
                return IntPtr.Zero;
            }
            if (msg == Native.WM_ERASEBKGND) return new IntPtr(1);
            if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_MOUSEMOVE || msg == Native.WM_LBUTTONUP)
            {
                FestiveWindow self = FromHandle(hWnd);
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
                FestiveWindow self = FromHandle(hWnd);
                if (self != null)
                {
                    uint newDpi = (uint)(wParam.ToInt64() & 0xFFFF);
                    Native.RECT work;
                    uint md;
                    ReadTargetMonitor(out work, out md);
                    self.UpdateScale(work, newDpi);
                    Native.RECT target = (Native.RECT)Marshal.PtrToStructure(lParam, typeof(Native.RECT));
                    int style = Native.WS_OVERLAPPED | Native.WS_CAPTION | Native.WS_SYSMENU | Native.WS_MINIMIZEBOX;
                    Native.RECT client = new Native.RECT();
                    client.Right = (int)Math.Round(DesignWidth * self.scale);
                    client.Bottom = (int)Math.Round(DesignHeight * self.scale);
                    Native.AdjustWindowRectEx(ref client, style, false, 0);
                    Native.SetWindowPos(hWnd, IntPtr.Zero, target.Left, target.Top, client.Right - client.Left, client.Bottom - client.Top, Native.SWP_NOZORDER);
                    Native.InvalidateRect(hWnd, IntPtr.Zero, false);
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
                FestiveWindow self = FromHandle(hWnd);
                if (self != null) self.Dispose();
                return IntPtr.Zero;
            }
            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private static FestiveWindow FromHandle(IntPtr hWnd)
        {
            for (int i = 0; i < instances.Count; i++) if (instances[i].hwnd == hWnd) return instances[i];
            return null;
        }

        // ---------------------------------------------------------------- layout
        private RectangleF R(float x, float y, float w, float h) { return new RectangleF(x * scale, y * scale, w * scale, h * scale); }
        private RectangleF MasterRect() { return R(Pad, 68f, ContentWidth, 52f); }
        private RectangleF ToggleRect(int i) { return R(Pad + (i % 3) * 203f, 150f + (i / 3) * 44f, 193f, 38f); }
        private RectangleF ThemeRect(int i) { return R(Pad + i * 203f, 440f, 193f, 48f); }
        private RectangleF KnobRect(int i) { return R(Pad + (i % 2) * 306f, 524f + (i / 2) * 48f, 294f, 42f); }
        private RectangleF BuddyPanelRect() { return R(Pad, 722f, ContentWidth, 92f); }
        private RectangleF BuddyMinusRect(int i) { RectangleF p = BuddyPanelRect(); return new RectangleF(p.Left + (12f + i * 96f) * scale, p.Top + 52f * scale, 22f * scale, 25f * scale); }
        private RectangleF BuddyPlusRect(int i) { RectangleF p = BuddyPanelRect(); return new RectangleF(p.Left + (78f + i * 96f) * scale, p.Top + 52f * scale, 22f * scale, 25f * scale); }
        private RectangleF ResetRect() { return R(Pad, 850f, 120f, 42f); }
        private RectangleF DoneRect() { return R(DesignWidth - Pad - 160f, 850f, 160f, 42f); }

        private bool GetFlag(int i)
        {
            switch (i)
            {
                case 0: return draft.SnowOnWindows; case 1: return draft.SnowOnTaskbar; case 2: return draft.SnowballsEnabled;
                case 3: return draft.GiftsEnabled; case 4: return draft.FootprintsEnabled; case 5: return draft.BuddiesEnabled;
                case 6: return draft.TreesEnabled; case 7: return draft.GarlandsEnabled; case 8: return draft.PlowEnabled;
                case 9: return draft.PlowAutoOnFull; case 10: return draft.ReindeerEnabled; case 11: return draft.SantaWithReindeer;
                case 12: return draft.Jingle; case 13: return draft.MusicEnabled; case 14: return draft.MusicShuffle;
                case 15: return draft.AuroraEnabled; case 16: return draft.FireworksEnabled; default: return draft.MeteorsEnabled;
            }
        }

        private void SetFlag(int i, bool v)
        {
            switch (i)
            {
                case 0: draft.SnowOnWindows = v; break; case 1: draft.SnowOnTaskbar = v; break; case 2: draft.SnowballsEnabled = v; break;
                case 3: draft.GiftsEnabled = v; break; case 4: draft.FootprintsEnabled = v; break; case 5: draft.BuddiesEnabled = v; break;
                case 6: draft.TreesEnabled = v; break; case 7: draft.GarlandsEnabled = v; break; case 8: draft.PlowEnabled = v; break;
                case 9: draft.PlowAutoOnFull = v; break; case 10: draft.ReindeerEnabled = v; break; case 11: draft.SantaWithReindeer = v; break;
                case 12: draft.Jingle = v; break; case 13: draft.MusicEnabled = v; break; case 14: draft.MusicShuffle = v; break;
                case 15: draft.AuroraEnabled = v; break; case 16: draft.FireworksEnabled = v; break; default: draft.MeteorsEnabled = v; break;
            }
        }

        private int GetTheme(int i)
        {
            return i == 0 ? draft.TreePlacement : (i == 1 ? draft.GarlandPreset : draft.PlowStyle);
        }

        private void SetTheme(int i, int v)
        {
            int mod = ThemeValues[i].Length;
            v = ((v % mod) + mod) % mod;
            if (i == 0) draft.TreePlacement = v; else if (i == 1) draft.GarlandPreset = v; else draft.PlowStyle = v;
        }

        // ---------------------------------------------------------------- paint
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
                    using (Graphics g = Graphics.FromImage(buffer)) Render(g, width, height);
                    using (Graphics screen = Graphics.FromHdc(hdc)) screen.DrawImageUnscaled(buffer, 0, 0);
                }
            }
            finally { Native.EndPaint(hWnd, ref ps); }
        }

        private void Render(Graphics g, int width, int height)
        {
            float s = scale;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            Rectangle full = new Rectangle(0, 0, width, height);
            using (LinearGradientBrush bg = new LinearGradientBrush(new Point(0, 0), new Point(width, height),
                Color.FromArgb(22, 24, 48), Color.FromArgb(13, 42, 66)))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = new Color[] { Color.FromArgb(20, 22, 47), Color.FromArgb(18, 33, 62), Color.FromArgb(12, 49, 67) };
                blend.Positions = new float[] { 0f, 0.55f, 1f };
                bg.InterpolationColors = blend;
                g.FillRectangle(bg, full);
            }
            // 柔和的极光与雪点，作为控制台自身的小背景。
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(18, 111, 231, 208))) g.FillEllipse(glow, (width * 0.52f), (-70f * s), 360f * s, 210f * s);
            using (SolidBrush glow2 = new SolidBrush(Color.FromArgb(16, 255, 165, 118))) g.FillEllipse(glow2, (-90f * s), height - 250f * s, 360f * s, 240f * s);
            using (SolidBrush dot = new SolidBrush(Color.FromArgb(42, 255, 255, 255)))
            {
                for (int i = 0; i < 44; i++)
                {
                    double fx = ((i * 137 + 29) % 997) / 997.0;
                    double fy = ((i * 73 + 53) % 883) / 883.0;
                    float r = (0.7f + (i % 3) * 0.55f) * s;
                    g.FillEllipse(dot, (float)(fx * width) - r, (float)(fy * height) - r, r * 2, r * 2);
                }
            }

            Color gold = Color.FromArgb(255, 207, 135);
            Color frost = Color.FromArgb(152, 224, 238);
            Color ink = Color.FromArgb(247, 249, 255);
            Color softInk = Color.FromArgb(182, 199, 222);
            using (Font titleFont = new Font("Microsoft YaHei UI", 23f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font subFont = new Font("Microsoft YaHei UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font secFont = new Font("Microsoft YaHei UI", 14f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font labelFont = new Font("Microsoft YaHei UI", 14f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font smallFont = new Font("Microsoft YaHei UI", 12f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font tinyFont = new Font("Microsoft YaHei UI", 11.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font valueFont = new Font("Microsoft YaHei UI", 13.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font btnFont = new Font("Microsoft YaHei UI", 14f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (SolidBrush white = new SolidBrush(ink))
            using (SolidBrush soft = new SolidBrush(softInk))
            using (SolidBrush goldBrush = new SolidBrush(gold))
            using (SolidBrush frostBrush = new SolidBrush(frost))
            using (SolidBrush panel = new SolidBrush(Color.FromArgb(27, 255, 255, 255)))
            using (SolidBrush panelHot = new SolidBrush(Color.FromArgb(46, 255, 255, 255)))
            using (SolidBrush track = new SolidBrush(Color.FromArgb(54, 255, 255, 255)))
            using (Pen border = new Pen(Color.FromArgb(39, 255, 255, 255)))
            using (Pen hotBorder = new Pen(Color.FromArgb(100, 255, 211, 148)))
            using (Pen checkPen = new Pen(Color.FromArgb(37, 34, 50), 2.3f * s))
            {
                checkPen.StartCap = LineCap.Round; checkPen.EndCap = LineCap.Round;
                g.DrawString("雪夜童话", titleFont, white, Pad * s - 1f * s, 15f * s);
                g.DrawString("桌面乐园  ·  SnowTale 冬日奇遇", subFont, frostBrush, (Pad + 129f) * s, 30f * s);
                // 标题右侧的小雪花
                DrawSnowflake(g, new Pen(Color.FromArgb(145, 255, 222, 165), 1.6f * s), (DesignWidth - 42f) * s, 37f * s, 10f * s);

                // 主开关
                RectangleF master = MasterRect();
                FillRound(g, master, 14f * s, draft.Enabled ? 54 : 27, 255, 194, 115, draft.Enabled ? hotBorder : border);
                g.DrawString(draft.Enabled ? "雪夜童话已开启" : "雪夜童话已暂停", labelFont, white, master.Left + 16f * s, master.Top + 8f * s);
                g.DrawString("圣诞伙伴、彩灯、礼物和极光的冬日奇遇；原版雪效始终保留", tinyFont, soft, master.Left + 16f * s, master.Top + 29f * s);
                DrawSwitch(g, new RectangleF(master.Right - 67f * s, master.Top + 12f * s, 48f * s, 25f * s), draft.Enabled, gold, frost);

                DrawSection(g, "场景开关", "点按任意小卡片即可开关", secFont, soft, white, frostBrush, 124f);
                for (int i = 0; i < ToggleLabels.Length; i++)
                {
                    RectangleF r = ToggleRect(i);
                    bool on = GetFlag(i);
                    bool hot = hover == "t" + i;
                    FillRound(g, r, 11f * s, on ? 32 : 21, 255, 255, 255, hot ? hotBorder : border);
                    float cx = r.Left + 19f * s, cy = r.Top + r.Height / 2f, cr = 8.5f * s;
                    if (on)
                    {
                        using (LinearGradientBrush onBrush = new LinearGradientBrush(new Point((int)(cx - cr), (int)(cy - cr)), new Point((int)(cx + cr), (int)(cy + cr)), Color.FromArgb(255, 210, 119), Color.FromArgb(255, 153, 118)))
                            g.FillEllipse(onBrush, cx - cr, cy - cr, cr * 2, cr * 2);
                        g.DrawLines(checkPen, new PointF[] { new PointF(cx - 4.2f * s, cy + 0.3f * s), new PointF(cx - 1.1f * s, cy + 3.4f * s), new PointF(cx + 4.8f * s, cy - 3.2f * s) });
                    }
                    else
                    {
                        g.FillEllipse(track, cx - cr, cy - cr, cr * 2, cr * 2);
                        g.DrawEllipse(border, cx - cr, cy - cr, cr * 2, cr * 2);
                    }
                    g.DrawString(ToggleLabels[i], smallFont, on ? white : soft, r.Left + 35f * s, r.Top + 10f * s);
                }

                DrawSection(g, "节日主题", "点按卡片切换样式", secFont, soft, white, frostBrush, 420f);
                for (int i = 0; i < ThemeLabels.Length; i++)
                {
                    RectangleF r = ThemeRect(i);
                    bool hot = hover == "c" + i;
                    FillRound(g, r, 11f * s, hot ? 38 : 27, 255, 255, 255, hot ? hotBorder : border);
                    g.DrawString(ThemeLabels[i], tinyFont, soft, r.Left + 12f * s, r.Top + 5f * s);
                    g.DrawString(ThemeValues[i][GetTheme(i)], labelFont, goldBrush, r.Left + 12f * s, r.Top + 22f * s);
                    g.DrawString("›", valueFont, soft, r.Right - 22f * s, r.Top + 22f * s);
                }

                DrawSection(g, "节奏调校", "拖动圆点微调，松开即生效", secFont, soft, white, frostBrush, 501f);
                for (int i = 0; i < knobs.Count; i++)
                {
                    Knob k = knobs[i];
                    RectangleF r = KnobRect(i);
                    double v = k.Get(draft);
                    bool hot = hover == "k" + i || dragIndex == i;
                    FillRound(g, r, 10f * s, hot ? 34 : 23, 255, 255, 255, hot ? hotBorder : border);
                    g.DrawString(k.Label, tinyFont, soft, r.Left + 12f * s, r.Top + 6f * s);
                    string text = k.Format(v);
                    SizeF vs = g.MeasureString(text, valueFont);
                    g.DrawString(text, valueFont, frostBrush, r.Right - 12f * s - vs.Width, r.Top + 5f * s);
                    float left = r.Left + 15f * s, right = r.Right - 15f * s, ty = r.Top + 30f * s;
                    FillRound(g, new RectangleF(left, ty - 2.2f * s, right - left, 4.4f * s), 2.2f * s, Color.FromArgb(55, 255, 255, 255), Color.FromArgb(55, 255, 255, 255));
                    double t = (v - k.Min) / (k.Max - k.Min);
                    if (t < 0) t = 0; if (t > 1) t = 1;
                    float tx = (float)(left + (right - left) * t);
                    if (tx > left + 1f) FillRound(g, new RectangleF(left, ty - 2.2f * s, tx - left, 4.4f * s), 2.2f * s, Color.FromArgb(255, 208, 130), Color.FromArgb(255, 158, 124));
                    using (SolidBrush halo = new SolidBrush(Color.FromArgb(55, 255, 211, 145))) g.FillEllipse(halo, tx - 9f * s, ty - 9f * s, 18f * s, 18f * s);
                    g.FillEllipse(white, tx - 6f * s, ty - 6f * s, 12f * s, 12f * s);
                }

                RectangleF bp = BuddyPanelRect();
                FillRound(g, bp, 12f * s, 24, 255, 255, 255, border);
                g.DrawString("伙伴人数", smallFont, white, bp.Left + 14f * s, bp.Top + 6f * s);
                g.DrawString("每位最多 3 只，0 表示请它先回家睡觉", tinyFont, soft, bp.Left + 86f * s, bp.Top + 8f * s);
                for (int i = 0; i < 6; i++)
                {
                    int count = draft.BuddyCounts[i];
                    float bx = bp.Left + (10f + i * 96f) * s;
                    using (StringFormat sf = new StringFormat()) { sf.Alignment = StringAlignment.Center; g.DrawString(BuddyNames[i], smallFont, count > 0 ? white : soft, new RectangleF(bx, bp.Top + 29f * s, 92f * s, 20f * s), sf); }
                    RectangleF minus = BuddyMinusRect(i), plus = BuddyPlusRect(i);
                    DrawStepper(g, minus, "−", count > 0, hover == "m" + i, goldBrush, soft, smallFont, border, track, panelHot);
                    DrawStepper(g, plus, "+", count < 3, hover == "p" + i, goldBrush, soft, smallFont, border, track, panelHot);
                    using (StringFormat sf = new StringFormat()) { sf.Alignment = StringAlignment.Center; g.DrawString(count.ToString(), valueFont, count > 0 ? frostBrush : soft, new RectangleF(bx + 30f * s, bp.Top + 54f * s, 42f * s, 22f * s), sf); }
                }

                using (StringFormat hintFormat = new StringFormat()) { hintFormat.Alignment = StringAlignment.Center; g.DrawString("改动即时生效并自动保存  ·  右键雪地可放雪球小炮", tinyFont, soft, new RectangleF(Pad * s, 826f * s, ContentWidth * s, 20f * s), hintFormat); }

                RectangleF reset = ResetRect();
                FillRound(g, reset, 10f * s, hover == "reset" ? 50 : 28, 255, 255, 255, hover == "reset" ? hotBorder : border);
                DrawCentered(g, "恢复默认", btnFont, white, reset);
                RectangleF done = DoneRect();
                using (LinearGradientBrush doneBrush = new LinearGradientBrush(new Point((int)done.Left, (int)done.Top), new Point((int)done.Right, (int)done.Bottom), Color.FromArgb(255, 205, 119), Color.FromArgb(244, 139, 110)))
                using (GraphicsPath dp = RoundPath(done, 10f * s))
                    g.FillPath(hover == "done" ? new SolidBrush(Color.FromArgb(255, 222, 154)) : (Brush)doneBrush, dp);
                DrawCentered(g, "完成，去玩雪", btnFont, new SolidBrush(Color.FromArgb(49, 36, 48)), done);
            }
        }

        private void DrawSection(Graphics g, string title, string hint, Font secFont, Brush soft, Brush white, Brush frost, float y)
        {
            g.DrawString(title, secFont, white, Pad * scale, y * scale);
            SizeF ts = g.MeasureString(title, secFont);
            g.DrawString(hint, new Font("Microsoft YaHei UI", 11f * scale, FontStyle.Regular, GraphicsUnit.Pixel), frost, Pad * scale + ts.Width + 12f * scale, (y + 1.5f) * scale);
        }

        private static void FillRound(Graphics g, RectangleF r, float radius, int argb, int r0, int g0, int b0, Pen border)
        {
            using (GraphicsPath p = RoundPath(r, radius))
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(argb, r0, g0, b0))) g.FillPath(b, p);
                if (border != null) g.DrawPath(border, p);
            }
        }

        private static void FillRound(Graphics g, RectangleF r, float radius, Color c1, Color c2)
        {
            using (GraphicsPath p = RoundPath(r, radius))
            using (SolidBrush b = new SolidBrush(c1)) g.FillPath(b, p);
        }

        private static void DrawSwitch(Graphics g, RectangleF sw, bool on, Color gold, Color frost)
        {
            using (GraphicsPath p = RoundPath(sw, sw.Height / 2f))
            {
                if (on) using (LinearGradientBrush b = new LinearGradientBrush(new Point((int)sw.Left, (int)sw.Top), new Point((int)sw.Right, (int)sw.Bottom), gold, Color.FromArgb(245, 139, 114))) g.FillPath(b, p);
                else using (SolidBrush b = new SolidBrush(Color.FromArgb(55, 255, 255, 255))) g.FillPath(b, p);
            }
            float kr = sw.Height / 2f - 3f;
            float kx = on ? sw.Right - kr - 3f : sw.Left + kr + 3f;
            using (SolidBrush knob = new SolidBrush(on ? Color.White : Color.FromArgb(206, 220, 234))) g.FillEllipse(knob, kx - kr, sw.Top + 3f, kr * 2, kr * 2);
        }

        private static void DrawStepper(Graphics g, RectangleF r, string glyph, bool enabled, bool hot, Brush gold, Brush soft, Font f, Pen border, Brush track, Brush hotBrush)
        {
            using (GraphicsPath p = RoundPath(r, 7f))
            {
                g.FillPath(enabled ? (hot ? hotBrush : B(46, 255, 255, 255)) : track, p);
                g.DrawPath(border, p);
            }
            using (SolidBrush b = new SolidBrush(enabled ? Color.FromArgb(224, 234, 247) : Color.FromArgb(95, 112, 136)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(glyph, f, enabled && hot ? gold : (Brush)b, r, sf);
            }
        }

        private static SolidBrush B(int a, int r, int g, int b) { return new SolidBrush(Color.FromArgb(a, r, g, b)); }

        private static void DrawSnowflake(Graphics g, Pen p, float cx, float cy, float r)
        {
            for (int i = 0; i < 6; i++)
            {
                double a = i * Math.PI / 3.0 + 0.26;
                float dx = (float)Math.Cos(a), dy = (float)Math.Sin(a);
                g.DrawLine(p, cx, cy, cx + dx * r, cy + dy * r);
                float bx = cx + dx * r * 0.62f, by = cy + dy * r * 0.62f;
                g.DrawLine(p, bx, by, bx + (dx * 0.35f - dy * 0.5f) * r, by + (dy * 0.35f + dx * 0.5f) * r);
                g.DrawLine(p, bx, by, bx + (dx * 0.35f + dy * 0.5f) * r, by + (dy * 0.35f - dx * 0.5f) * r);
            }
        }

        private static void DrawCentered(Graphics g, string text, Font f, Brush b, RectangleF r)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, b, r, sf);
            }
        }

        private static GraphicsPath RoundPath(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d > rect.Width) d = rect.Width;
            if (d > rect.Height) d = rect.Height;
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // ---------------------------------------------------------------- input
        private void ApplyLive()
        {
            draft.Normalize();
            if (applied != null) applied(draft.Clone());
            Native.InvalidateRect(hwnd, IntPtr.Zero, false);
        }

        private void OnMouseDown(int x, int y)
        {
            if (MasterRect().Contains(x, y)) { draft.Enabled = !draft.Enabled; ApplyLive(); return; }
            for (int i = 0; i < ToggleLabels.Length; i++)
                if (ToggleRect(i).Contains(x, y)) { SetFlag(i, !GetFlag(i)); ApplyLive(); return; }
            for (int i = 0; i < ThemeLabels.Length; i++)
                if (ThemeRect(i).Contains(x, y)) { SetTheme(i, GetTheme(i) + 1); ApplyLive(); return; }
            for (int i = 0; i < knobs.Count; i++)
            {
                RectangleF r = KnobRect(i);
                if (r.Contains(x, y))
                {
                    dragIndex = i;
                    SetKnobFromX(i, x);
                    Native.SetCapture(hwnd);
                    Native.InvalidateRect(hwnd, IntPtr.Zero, false);
                    return;
                }
            }
            for (int i = 0; i < 6; i++)
            {
                if (BuddyMinusRect(i).Contains(x, y)) { draft.BuddyCounts[i] = Math.Max(0, draft.BuddyCounts[i] - 1); ApplyLive(); return; }
                if (BuddyPlusRect(i).Contains(x, y)) { draft.BuddyCounts[i] = Math.Min(3, draft.BuddyCounts[i] + 1); ApplyLive(); return; }
            }
            if (ResetRect().Contains(x, y))
            {
                draft = new FestiveSettings();
                draft.Normalize();
                ApplyLive();
                return;
            }
            if (DoneRect().Contains(x, y))
            {
                if (applied != null) applied(draft.Clone());
                Native.DestroyWindow(hwnd);
            }
        }

        private void SetKnobFromX(int index, int x)
        {
            Knob k = knobs[index];
            RectangleF r = KnobRect(index);
            float left = r.Left + 15f * scale, right = r.Right - 15f * scale;
            double t = (x - left) / (right - left);
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            double raw = k.Min + t * (k.Max - k.Min);
            double steps = Math.Round((raw - k.Min) / k.Step);
            double v = k.Min + steps * k.Step;
            if (v < k.Min) v = k.Min;
            if (v > k.Max) v = k.Max;
            k.Set(draft, v);
            Native.InvalidateRect(hwnd, IntPtr.Zero, false);
        }

        private string HitTest(int x, int y)
        {
            if (MasterRect().Contains(x, y)) return "master";
            for (int i = 0; i < ToggleLabels.Length; i++) if (ToggleRect(i).Contains(x, y)) return "t" + i;
            for (int i = 0; i < ThemeLabels.Length; i++) if (ThemeRect(i).Contains(x, y)) return "c" + i;
            for (int i = 0; i < knobs.Count; i++) if (KnobRect(i).Contains(x, y)) return "k" + i;
            for (int i = 0; i < 6; i++)
            {
                if (BuddyMinusRect(i).Contains(x, y)) return "m" + i;
                if (BuddyPlusRect(i).Contains(x, y)) return "p" + i;
            }
            if (ResetRect().Contains(x, y)) return "reset";
            if (DoneRect().Contains(x, y)) return "done";
            return "";
        }

        private void OnMouseMove(int x, int y)
        {
            bool repaint = false;
            if (dragIndex >= 0) { SetKnobFromX(dragIndex, x); repaint = true; }
            string h = HitTest(x, y);
            if (h != hover)
            {
                hover = h;
                Native.SetCursor(Native.LoadCursor(IntPtr.Zero, h.Length > 0 ? Native.IDC_HAND : Native.IDC_ARROW));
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
                ApplyLive();
            }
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

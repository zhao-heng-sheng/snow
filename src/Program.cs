using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace SnowEffect
{
    public class MonitorInfo
    {
        public Rectangle Bounds;
        public uint Dpi;
    }

    public class App : ApplicationContext
    {
        private readonly List<OverlayWindow> overlays = new List<OverlayWindow>();
        private readonly SnowSettings settings = SnowSettings.Default();
        private readonly object sync = new object();
        private NotifyIcon tray;
        private SettingsForm settingsForm;
        private Icon appIcon;
        private string lastMonitorSignature = "";
        private int frames;
        private readonly Stopwatch frameWatch = new Stopwatch();
        private Thread renderThread;
        private volatile bool running = true;
        private System.Windows.Forms.Timer monitorTimer;

        private const double TargetFps = 60.0;

        public App()
        {
            appIcon = LoadIcon();
            CreateTray();

            lock (sync)
            {
                RebuildOverlays();
            }

            renderThread = new Thread(RenderLoop);
            renderThread.IsBackground = true;
            renderThread.Priority = ThreadPriority.AboveNormal;
            renderThread.Start();

            // Monitor topology is checked on the UI thread: monitor enumeration coordinates depend
            // on the calling thread's DPI awareness context, and the UI thread is PerMonitorV2.
            monitorTimer = new System.Windows.Forms.Timer();
            monitorTimer.Interval = 1000;
            monitorTimer.Tick += delegate { CheckMonitors(); };
            monitorTimer.Start();
        }

        private static Icon LoadIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                Stream s = asm.GetManifestResourceStream("snow.ico");
                if (s != null) return new Icon(s);
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("icon load failed: " + ex.Message);
            }
            return SystemIcons.Application;
        }

        private void CreateTray()
        {
            tray = new NotifyIcon();
            tray.Icon = appIcon;
            tray.Text = "下雪特效";
            tray.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("设置", null, delegate { OpenSettings(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitApp(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenSettings(); };
        }

        private void RenderLoop()
        {
            // New threads do not necessarily inherit the process DPI context; make sure the
            // render thread queries monitor geometry in physical pixels.
            try
            {
                Native.SetThreadDpiAwarenessContext(new IntPtr(-4));
            }
            catch (Exception)
            {
            }
            Stopwatch clock = Stopwatch.StartNew();
            long nextFrame = 0;
            long frameTicks = (long)(Stopwatch.Frequency / TargetFps);
            while (running)
            {
                long now = clock.ElapsedTicks;
                if (now >= nextFrame)
                {
                    nextFrame += frameTicks;
                    if (nextFrame < now) nextFrame = now + frameTicks;
                    try
                    {
                        RenderFrame();
                    }
                    catch (Exception ex)
                    {
                        DebugLog.WriteAlways("render failed: " + ex.GetType().Name + " " + ex.Message);
                    }
                }
                else
                {
                    Thread.Sleep(1);
                }
            }
        }

        private void RenderFrame()
        {
            frames++;
            Native.POINT pt;
            if (!Native.GetCursorPos(out pt)) pt = new Native.POINT(-1, -1);

            frameWatch.Reset();
            frameWatch.Start();
            lock (sync)
            {
                for (int i = 0; i < overlays.Count; i++)
                {
                    try
                    {
                        overlays[i].Update(pt.X, pt.Y);
                    }
                    catch (Exception ex)
                    {
                        DebugLog.WriteAlways("tick update failed: " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            frameWatch.Stop();

            if (frames % 600 == 0)
            {
                lock (sync)
                {
                    DebugLog.Write("frames=" + frames + " frameMs=" + frameWatch.Elapsed.TotalMilliseconds.ToString("F2") + " overlays=" + overlays.Count);
                    if (overlays.Count > 0)
                    {
                        DebugLog.Write("  engineMs=" + overlays[0].LastEngineMs.ToString("F2") +
                            " renderMs=" + overlays[0].LastRenderMs.ToString("F2") +
                            " presentMs=" + overlays[0].LastPresentMs.ToString("F2"));
                    }
                }
            }

            }

        private void CheckMonitors()
        {
            try
            {
                List<MonitorInfo> monitors = GetMonitors();
                string sig = Signature(monitors);
                if (sig != lastMonitorSignature)
                {
                    DebugLog.Write("display change detected");
                    lock (sync)
                    {
                        RebuildOverlays();
                    }
                }
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("monitor check failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        private void RebuildOverlays()
        {
            OverlayWindow.CloseAll();
            overlays.Clear();

            List<MonitorInfo> monitors = GetMonitors();
            uint systemDpi = 96;
            try
            {
                systemDpi = Native.GetDpiForSystem();
            }
            catch (Exception)
            {
                systemDpi = 96;
            }
            if (systemDpi < 48) systemDpi = 96;
            int seed = Environment.TickCount;
            foreach (MonitorInfo m in monitors)
            {
                try
                {
                    DebugLog.Write("monitor bounds=" + m.Bounds + " dpi=" + m.Dpi + " systemDpi=" + systemDpi);
                    OverlayWindow w = new OverlayWindow(m.Bounds, m.Dpi, systemDpi, settings, seed++);
                    overlays.Add(w);
                }
                catch (Exception ex)
                {
                    DebugLog.WriteAlways("overlay create failed: " + ex.GetType().Name + " " + ex.Message);
                }
            }
            lastMonitorSignature = Signature(monitors);
        }

        private static List<MonitorInfo> GetMonitors()
        {
            List<MonitorInfo> list = new List<MonitorInfo>();
            Native.MonitorEnumProc proc = delegate(IntPtr hMon, IntPtr hdc, ref Native.RECT rect, IntPtr data)
            {
                Native.MONITORINFO mi = new Native.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                if (Native.GetMonitorInfo(hMon, ref mi))
                {
                    uint dx = 96, dy = 96;
                    try
                    {
                        if (Native.GetDpiForMonitor(hMon, 0, out dx, out dy) != 0) dx = 96;
                    }
                    catch (Exception)
                    {
                        dx = 96;
                    }
                    if (dx < 48) dx = 96;
                    MonitorInfo info = new MonitorInfo();
                    info.Bounds = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
                    info.Dpi = dx;
                    list.Add(info);
                }
                return true;
            };
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
            return list;
        }

        private static string Signature(List<MonitorInfo> monitors)
        {
            List<string> parts = new List<string>();
            foreach (MonitorInfo m in monitors)
            {
                parts.Add(m.Bounds.X + "," + m.Bounds.Y + "," + m.Bounds.Width + "," + m.Bounds.Height + "," + m.Dpi);
            }
            parts.Sort();
            return string.Join("|", parts.ToArray());
        }

        private void OpenSettings()
        {
            if (settingsForm != null && !settingsForm.IsDisposed)
            {
                settingsForm.Activate();
                return;
            }
            settingsForm = new SettingsForm(settings, appIcon);
            settingsForm.Applied += delegate(SnowSettings s)
            {
                DebugLog.Write("applied size=" + s.Size + " quantity=" + s.Quantity + " speed=" + s.Speed +
                    " accumulation=" + s.Accumulation + " accumulationSpeed=" + s.AccumulationSpeed);
                settings.Size = s.Size;
                settings.Quantity = s.Quantity;
                settings.Speed = s.Speed;
                settings.Accumulation = s.Accumulation;
                settings.AccumulationSpeed = s.AccumulationSpeed;
                lock (sync)
                {
                    foreach (OverlayWindow w in overlays)
                    {
                        w.ApplySettings(settings);
                    }
                }
            };
            settingsForm.FormClosed += delegate { settingsForm = null; };
            settingsForm.Show();
            settingsForm.Activate();
            settingsForm.BringToFront();
        }

        private void ExitApp()
        {
            running = false;
            if (monitorTimer != null)
            {
                monitorTimer.Stop();
                monitorTimer.Dispose();
            }
            if (renderThread != null && renderThread.IsAlive)
            {
                renderThread.Join(300);
            }
            if (settingsForm != null && !settingsForm.IsDisposed) settingsForm.Close();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
            }
            lock (sync)
            {
                OverlayWindow.CloseAll();
            }
            Native.timeEndPeriod(1);
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (appIcon != null) appIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        [STAThread]
        private static void Main()
        {
            Native.timeBeginPeriod(1);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Application.Run(new App());
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("fatal: " + ex);
                throw;
            }
            finally
            {
                Native.timeEndPeriod(1);
            }
        }
    }
}
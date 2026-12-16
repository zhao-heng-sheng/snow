using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading;

namespace SnowEffect
{
    public class MonitorInfo
    {
        public Rectangle Bounds;
        public uint Dpi;
    }

    /// <summary>
    /// Application core: tray icon, monitor overlays and the 60 fps render thread.
    /// Runs on a plain Win32 message loop (no WinForms) to keep the memory footprint low.
    /// </summary>
    public sealed class App
    {
        private readonly List<IOverlay> overlays = new List<IOverlay>();
        private readonly SnowSettings settings = SnowSettings.Default();
        private FestiveSettings festive = new FestiveSettings();
        private readonly object sync = new object();
        private TrayIcon tray;
        private SettingsWindow settingsWindow;
        private FestiveWindow festiveWindow;
        private WindowTracker windowTracker;
        private string lastMonitorSignature = "";
        private int frames;
        private double frameAccumMs;
        private double frameMaxMs;
        private double trackerMs;
        private readonly Stopwatch statsClock = new Stopwatch();
        private bool statsEnabled;
        private long lastFrameStart;
        private readonly Stopwatch frameWatch = new Stopwatch();
        private Thread renderThread;
        private volatile bool running = true;
        private bool shuttingDown;
        private GpuContext gpu;
        private bool gpuTried;
        private uint systemDpi = 96;

        private const double TargetFps = 60.0;

        public void Start()
        {
            systemDpi = GetSystemDpi();
            // Test hook: the settings window is the normal way to flip the two-end spill, but a
            // headless verification run has nobody to click the switch.
            if (Environment.GetEnvironmentVariable("SNOW_LEDGE_SPILL") == "1") settings.LedgeSpill = true;
            DebugLog.Write("ledgeSpill=" + settings.LedgeSpill);
            windowTracker = new WindowTracker();
            festive = FestiveSettings.Load();
            if (Environment.GetEnvironmentVariable("SNOW_FESTIVE") == "0") festive.Enabled = false;
            statsEnabled = Environment.GetEnvironmentVariable("SNOW_STATS") == "1";
            if (statsEnabled) statsClock.Start();
            HolidayPlayer.Initialize(festive.MusicVolume, festive.MusicShuffle);
            if (festive.MusicEnabled && festive.Enabled) HolidayPlayer.Play();
            if (!TestSmallWindow)
            {
                tray = new TrayIcon(OpenSettings, ExitApp);
                if (!tray.Added)
                {
                    // The icon is retried on a timer inside the tray window; a logon race with
                    // explorer must not spawn a second control surface on the desktop.
                    DebugLog.WriteAlways("notification area not ready yet, retrying in the background");
                }
            }
            lock (sync)
            {
                RebuildOverlays();
            }

            renderThread = new Thread(RenderLoop);
            renderThread.IsBackground = true;
            renderThread.Priority = ThreadPriority.AboveNormal;
            renderThread.Start();
            // Test hook: lets an automated visual check open the control console without
            // depending on the notification-area icon (which cannot be clicked from CI).
            if (Environment.GetEnvironmentVariable("SNOW_OPEN_FESTIVE") == "1") OpenFestiveSettings();
        }

        private static bool TestSmallWindow
        {
            get { return Environment.GetEnvironmentVariable("SNOW_TEST_SMALL") == "1"; }
        }

        /// <summary>Optional fixed sim seed (SNOW_SEED) so two renderer runs can be compared.</summary>
        private static int ReadSeed()
        {
            string value = Environment.GetEnvironmentVariable("SNOW_SEED");
            int seed;
            if (!string.IsNullOrEmpty(value) && int.TryParse(value, out seed)) return seed;
            return Environment.TickCount;
        }

        private static uint GetSystemDpi()
        {
            uint dpi = 96;
            try
            {
                dpi = Native.GetDpiForSystem();
            }
            catch (Exception)
            {
                dpi = 96;
            }
            if (dpi < 48) dpi = 96;
            return dpi;
        }

        private void RenderLoop()
        {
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
                    // A stall that lands between frames (a gen2 collection, a DWM hiccup,
                    // the disk) never shows up inside RenderFrame, but the animation still
                    // freezes for that long. Record the gap so it can't hide.
                    if (DebugLog.Enabled)
                    {
                        if (lastFrameStart != 0)
                        {
                            double gapMs = (now - lastFrameStart) * 1000.0 / Stopwatch.Frequency;
                            if (gapMs > 40.0)
                            {
                                DebugLog.Write("hitch gap=" + gapMs.ToString("F1") +
                                    " f=" + frames +
                                    " gc=" + GC.CollectionCount(0) + "/" + GC.CollectionCount(1) + "/" + GC.CollectionCount(2) +
                                    " heapMB=" + (GC.GetTotalMemory(false) / (1024 * 1024)) +
                                    " presSkip=" + SkippedPresents());
                            }
                        }
                        lastFrameStart = now;
                    }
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

            if (windowTracker != null && frames % 8 == 1)
            {
                long r0 = System.Diagnostics.Stopwatch.GetTimestamp();
                windowTracker.Refresh();
                trackerMs = (System.Diagnostics.Stopwatch.GetTimestamp() - r0) / (System.Diagnostics.Stopwatch.Frequency / 1000.0);
            }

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
                        DebugLog.WriteAlways("overlay update failed: " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            frameWatch.Stop();
            double frameMs = frameWatch.Elapsed.TotalMilliseconds;
            frameAccumMs += frameMs;
            if (frameMs > frameMaxMs) frameMaxMs = frameMs;

            // One line per slow frame so a stall can be pinned to simulation, drawing,
            // the D2D flush or the DXGI commit instead of the whole frame.
            if (frameMs > 15.0 && DebugLog.Enabled)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("spike f=").Append(frames).Append(" ms=").Append(frameMs.ToString("F1"));
                lock (sync)
                {
                    for (int i = 0; i < overlays.Count && i < 4; i++)
                    {
                        GpuOverlayWindow g = overlays[i] as GpuOverlayWindow;
                        if (g == null) continue;
                        sb.Append(" ov").Append(i)
                          .Append("[sim=").Append(g.SimMs.ToString("F1"))
                          .Append(" render=").Append(g.RenderMs.ToString("F1"))
                          .Append(" endDraw=").Append(g.EndDrawMs.ToString("F1"))
                          .Append(" present=").Append(g.PresentMs.ToString("F1"))
                          .Append(i == 0 ? (g.IsPrimary ? " main]" : " sec]") : "]");
                    }
                }
                DebugLog.Write(sb.ToString());
            }

            if (frames % 600 == 0)
            {
                // Reclaim the managed wrappers the draw calls leave behind, but only when
                // the heap actually grew. A forced gen2 collection every ten seconds
                // suspends the render thread and reads as a regular, felt hitch.
                if (GC.GetTotalMemory(false) > 64L * 1024 * 1024)
                {
                    GC.Collect(2, GCCollectionMode.Optimized, false);
                }
                DebugLog.Write("frames=" + frames +
                    " frameAvgMs=" + (frameAccumMs / 600.0).ToString("F2") +
                    " frameMaxMs=" + frameMaxMs.ToString("F2") +
                    " trackerMs=" + trackerMs.ToString("F2") +
                    " overlays=" + overlays.Count + " presSkip=" + SkippedPresents());
                frameAccumMs = 0;
                frameMaxMs = 0;
            }

            if (frames % 30 == 0 && festive.MusicEnabled && festive.Enabled) HolidayPlayer.Update();

            if (statsEnabled && frames % 300 == 0)
            {
                double seconds = statsClock.Elapsed.TotalSeconds;
                statsClock.Restart();
                System.Text.StringBuilder stat = new System.Text.StringBuilder();
                stat.Append("stats fps=").Append((300.0 / Math.Max(0.001, seconds)).ToString("F1"))
                    .Append(" loopMs=").Append((seconds * 1000.0 / 300.0).ToString("F2"))
                    .Append(" frameLastMs=").Append((frameMs).ToString("F2"));
                lock (sync)
                {
                    for (int i = 0; i < overlays.Count; i++)
                    {
                        GpuOverlayWindow g = overlays[i] as GpuOverlayWindow;
                        if (g == null) continue;
                        stat.Append(" ov").Append(i).Append("[renders=").Append(g.RenderCount)
                            .Append(" sim=").Append(g.SimMs.ToString("F1"))
                            .Append(" render=").Append(g.RenderMs.ToString("F1"))
                            .Append(" endDraw=").Append(g.EndDrawMs.ToString("F1"))
                            .Append(" present=").Append(g.PresentMs.ToString("F1")).Append("]");
                    }
                }
                DebugLog.WriteAlways(stat.ToString());
            }

            // Detect monitor hot-plug / resolution / DPI changes once a second.
            if (frames % 60 == 0)
            {
                CheckMonitors();
            }
        }

        private void CheckMonitors()
        {
            if (TestSmallWindow) return;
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
            CloseOverlays();

            List<MonitorInfo> monitors = GetMonitors();
            if (TestSmallWindow)
            {
                MonitorInfo probe = new MonitorInfo();
                probe.Bounds = new Rectangle(100, 100, 400, 300);
                probe.Dpi = systemDpi;
                monitors = new List<MonitorInfo>();
                monitors.Add(probe);
            }

            if (!gpuTried)
            {
                gpuTried = true;
                if (!string.Equals(Environment.GetEnvironmentVariable("SNOW_RENDERER"), "cpu", StringComparison.OrdinalIgnoreCase))
                {
                    gpu = GpuContext.TryCreate();
                }
            }

            if (gpu != null)
            {
                try
                {
                    int gpuSeed = ReadSeed();
                    int secondary = 0;
                    foreach (MonitorInfo m in monitors)
                    {
                        DebugLog.Write("gpu monitor bounds=" + m.Bounds + " dpi=" + m.Dpi + " systemDpi=" + systemDpi);
                        GpuOverlayWindow window = new GpuOverlayWindow(gpu, windowTracker, m.Bounds, m.Dpi, systemDpi, settings, gpuSeed++, festive);
                        bool primary = m.Bounds.X <= 0 && m.Bounds.Y <= 0 &&
                            m.Bounds.X + m.Bounds.Width > 0 && m.Bounds.Y + m.Bounds.Height > 0;
                        window.IsPrimary = primary;
                        window.StaggerIndex = primary ? -1 : secondary++;
                        overlays.Add(window);
                    }
                    lastMonitorSignature = Signature(monitors);
                    return;
                }
                catch (Exception ex)
                {
                    DebugLog.WriteAlways("gpu overlay failed, falling back to software: " + ex.GetType().Name + " " + ex.Message);
                    CloseOverlays();
                }
            }

            int seed = ReadSeed();
            foreach (MonitorInfo m in monitors)
            {
                try
                {
                    DebugLog.Write("software monitor bounds=" + m.Bounds + " dpi=" + m.Dpi + " systemDpi=" + systemDpi);
                    overlays.Add(new OverlayWindow(windowTracker, m.Bounds, m.Dpi, systemDpi, settings, seed++));
                }
                catch (Exception ex)
                {
                    DebugLog.WriteAlways("overlay create failed: " + ex.GetType().Name + " " + ex.Message);
                }
            }
            lastMonitorSignature = Signature(monitors);
        }

        private void CloseOverlays()
        {
            for (int i = 0; i < overlays.Count; i++)
            {
                try
                {
                    overlays[i].Close();
                }
                catch (Exception)
                {
                }
            }
            overlays.Clear();
        }

        /// <summary>
        /// Keeps only one monitor when SNOW_TEST_SCREEN names it, so a verification run does
        /// not cover the whole desktop. The index counts the monitors from left to right.
        /// </summary>
        private static List<MonitorInfo> LimitToTestScreen(List<MonitorInfo> monitors)
        {
            string filter = Environment.GetEnvironmentVariable("SNOW_TEST_SCREEN");
            if (string.IsNullOrEmpty(filter) || monitors.Count <= 1) return monitors;

            int index;
            if (!int.TryParse(filter, out index)) return monitors;

            monitors.Sort(delegate(MonitorInfo a, MonitorInfo b) { return a.Bounds.X.CompareTo(b.Bounds.X); });
            if (index < 0 || index >= monitors.Count)
            {
                DebugLog.WriteAlways("SNOW_TEST_SCREEN=" + filter + " out of range, using all screens");
                return monitors;
            }

            List<MonitorInfo> one = new List<MonitorInfo>();
            one.Add(monitors[index]);
            if (!testScreenLogged)
            {
                testScreenLogged = true;
                DebugLog.Write("test screen limited to index " + index + " bounds=" + monitors[index].Bounds);
            }
            return one;
        }

        private static bool testScreenLogged;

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
            return LimitToTestScreen(list);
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
            if (settingsWindow != null)
            {
                settingsWindow.Focus();
                return;
            }
            settingsWindow = new SettingsWindow(settings, ApplySettings, OnSettingsClosed, ExitApp, OpenFestiveSettings);
        }

        private void OnSettingsClosed()
        {
            settingsWindow = null;
        }

        private void OpenFestiveSettings()
        {
            if (festiveWindow != null)
            {
                festiveWindow.Focus();
                return;
            }
            festiveWindow = new FestiveWindow(festive, ApplyFestiveSettings, OnFestiveClosed, ExitApp);
        }

        private void OnFestiveClosed()
        {
            festiveWindow = null;
        }

        private void ApplyFestiveSettings(FestiveSettings next)
        {
            if (next == null) return;
            festive = next.Clone();
            festive.Normalize();
            festive.Save();
            HolidayPlayer.SetVolume(festive.MusicVolume);
            HolidayPlayer.SetShuffle(festive.MusicShuffle);
            if (!festive.Enabled || !festive.MusicEnabled) HolidayPlayer.Stop();
            else if (!HolidayPlayer.IsOpened || HolidayPlayer.IsPaused) HolidayPlayer.Play();
            lock (sync)
            {
                for (int i = 0; i < overlays.Count; i++)
                {
                    GpuOverlayWindow gpuOverlay = overlays[i] as GpuOverlayWindow;
                    if (gpuOverlay != null) gpuOverlay.ApplyFestiveSettings(festive);
                }
            }
        }

        private void ApplySettings(SnowSettings s)
        {
            DebugLog.Write("applied size=" + s.Size + " quantity=" + s.Quantity + " speed=" + s.Speed +
                " depth=" + s.DepthPercent + " accumulationSpeed=" + s.AccumulationSpeed +
                " meltSpeed=" + s.MeltSpeed + " meltRadius=" + s.MeltRadius + " ledgeSpill=" + s.LedgeSpill);
            settings.Size = s.Size;
            settings.Quantity = s.Quantity;
            settings.Speed = s.Speed;
            settings.DepthPercent = s.DepthPercent;
            settings.MeltSpeed = s.MeltSpeed;
            settings.MeltRadius = s.MeltRadius;
            settings.AccumulationSpeed = s.AccumulationSpeed;
            settings.LedgeSpill = s.LedgeSpill;
            lock (sync)
            {
                for (int i = 0; i < overlays.Count; i++)
                {
                    try
                    {
                        overlays[i].ApplySettings(settings);
                    }
                    catch (Exception ex)
                    {
                        DebugLog.WriteAlways("apply settings failed: " + ex.Message);
                    }
                }
            }
        }

        private void ExitApp()
        {
            Native.PostQuitMessage(0);
        }

        public void Shutdown()
        {
            if (shuttingDown) return;
            shuttingDown = true;
            running = false;
            if (renderThread != null && renderThread.IsAlive)
            {
                renderThread.Join(500);
            }
            if (settingsWindow != null)
            {
                settingsWindow.Dispose();
                settingsWindow = null;
            }
            if (festiveWindow != null)
            {
                festiveWindow.Dispose();
                festiveWindow = null;
            }
            HolidayPlayer.Shutdown();

            if (tray != null)
            {
                tray.Dispose();
                tray = null;
            }
            lock (sync)
            {
                CloseOverlays();
                if (gpu != null)
                {
                    gpu.Dispose();
                    gpu = null;
                }
            }
        }

        /// <summary>Frames the secondary overlays held back since start, for the periodic log.</summary>
        private long SkippedPresents()
        {
            long total = 0;
            lock (sync)
            {
                for (int i = 0; i < overlays.Count; i++)
                {
                    GpuOverlayWindow g = overlays[i] as GpuOverlayWindow;
                    if (g != null) total += g.SkippedPresents;
                }
            }
            return total;
        }
    }

    internal static class Program
    {
        private const string InstanceName = "SnowEffect.SingleInstance.v25";

        [STAThread]
        private static void Main()
        {
            // The GPU bindings live inside this executable. Install the resolver before the JIT
            // reaches anything that mentions a SharpDX type: Main only calls the helper, and the
            // real body sits in a non-inlined method that gets compiled afterwards.
            EmbeddedAssemblies.Install();
            Run();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Run()
        {
            // One effect per desktop: a second start only asks the running copy to show its
            // settings window, so nobody ends up with two overlapping snow layers.
            bool createdNew;
            Mutex instanceMutex = new Mutex(true, InstanceName, out createdNew);
            if (!createdNew)
            {
                bool signalled = false;
                try
                {
                    signalled = TrayIcon.SignalExistingInstance();
                }
                catch (Exception)
                {
                }
                DebugLog.WriteAlways("second instance, signalled existing=" + signalled);
                if (signalled)
                {
                    instanceMutex.Dispose();
                    return;
                }
            }

            Native.timeBeginPeriod(1);
            App app = new App();
            try
            {
                app.Start();
                Native.MSG msg;
                while (Native.GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    Native.TranslateMessage(ref msg);
                    Native.DispatchMessage(ref msg);
                }
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("fatal: " + ex);
            }
            finally
            {
                app.Shutdown();
                Native.timeEndPeriod(1);
                instanceMutex.Dispose();
            }
        }
    }
}

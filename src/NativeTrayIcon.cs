using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// Native notification-area icon (Shell_NotifyIcon) with a right-click menu and
    /// double-click action. Avoids pulling in System.Windows.Forms just for a tray icon.
    /// </summary>
    internal sealed class TrayIcon : IDisposable
    {
        private const uint TrayId = 1;
        private const uint CmdSettings = 1001;
        private const uint CmdExit = 1002;
        private const uint CallbackMessage = Native.WM_APP + 1;
        private const uint OpenSettingsMessage = Native.WM_APP + 2;
        private static readonly IntPtr RetryTimerId = new IntPtr(2);
        private const int MaxRetries = 30;
        private int retries;

        private readonly Action onSettings;
        private readonly Action onExit;
        private IntPtr hwnd;
        private IntPtr hIcon;
        private bool disposed;
        private bool added;
        private static ushort classAtom;
        private static IntPtr classNamePtr;
        private static Native.WndProcDelegate procKeepAlive;
        private static uint taskbarCreatedMessage;

        public bool Added { get { return added; } }

        public TrayIcon(Action onSettings, Action onExit)
        {
            this.onSettings = onSettings;
            this.onExit = onExit;
            EnsureClass();
            hwnd = Native.CreateWindowEx(0, (IntPtr)classAtom, IntPtr.Zero, 0, 0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, Native.GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
            {
                throw new InvalidOperationException("tray window creation failed: " + Marshal.GetLastWin32Error());
            }
            taskbarCreatedMessage = Native.RegisterWindowMessage("TaskbarCreated");
            hIcon = LoadAppIcon();
            if (hIcon == IntPtr.Zero)
            {
                hIcon = Native.LoadIcon(IntPtr.Zero, new IntPtr(32512));
            }
            instances.Add(this);
            AddIcon();
            if (!added)
            {
                // Shell_NotifyIcon fails while explorer is still building the tray (logon race,
                // explorer restart). Nothing else would ever retry it, so arm the timer here.
                ScheduleRetry();
            }
        }

        /// <summary>Arms one more add attempt, with a short back-off while explorer settles.</summary>
        private void ScheduleRetry()
        {
            if (disposed || added || hwnd == IntPtr.Zero) return;
            if (retries >= MaxRetries) return;
            uint delay = 400u << Math.Min(retries, 3);   // 400, 800, 1600, 3200, 3200 ms ...
            if (delay > 3200) delay = 3200;
            Native.SetTimer(hwnd, RetryTimerId, delay, IntPtr.Zero);
        }

        private static void EnsureClass()
        {
            if (classAtom != 0) return;
            procKeepAlive = new Native.WndProcDelegate(WndProc);
            classNamePtr = Marshal.StringToHGlobalUni("SnowEffectTrayWindow");
            Native.WNDCLASS wc = new Native.WNDCLASS();
            wc.lpfnWndProc = Marshal.GetFunctionPointerForDelegate(procKeepAlive);
            wc.hInstance = Native.GetModuleHandle(null);
            wc.lpszClassName = classNamePtr;
            classAtom = Native.RegisterClass(ref wc);
            if (classAtom == 0)
            {
                throw new InvalidOperationException("tray class registration failed: " + Marshal.GetLastWin32Error());
            }
        }

        private static IntPtr LoadAppIcon()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                IntPtr large, small;
                uint count = Native.ExtractIconEx(exe, 0, out large, out small, 1);
                if (count > 0 && small != IntPtr.Zero)
                {
                    if (large != IntPtr.Zero) Native.DestroyIcon(large);
                    return small;
                }
            }
            catch (Exception)
            {
            }
            return IntPtr.Zero;
        }

        private void AddIcon()
        {
            Native.NOTIFYICONDATA data = new Native.NOTIFYICONDATA();
            data.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATA));
            data.hWnd = hwnd;
            data.uID = TrayId;
            data.uFlags = Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP;
            data.uCallbackMessage = CallbackMessage;
            data.hIcon = hIcon;
            data.szTip = "下雪特效";
            added = Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
            int err = Marshal.GetLastWin32Error();
            if (added) DebugLog.Write("tray add=1 hwnd=" + hwnd + " icon=" + hIcon);
            else DebugLog.WriteAlways("tray add failed (NIM_ADD) hwnd=" + hwnd + " icon=" + hIcon +
                " cbSize=" + data.cbSize + " err=" + err);
        }

        private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == CallbackMessage)
            {
                int evt = (int)(lParam.ToInt64() & 0xFFFF);
                if (evt == Native.WM_LBUTTONDBLCLK)
                {
                    TrayIcon self = FromHandle(hWnd);
                    if (self != null) self.InvokeSettings();
                    return IntPtr.Zero;
                }
                if (evt == Native.WM_RBUTTONUP)
                {
                    TrayIcon self = FromHandle(hWnd);
                    if (self != null) self.ShowMenu();
                    return IntPtr.Zero;
                }
                return IntPtr.Zero;
            }
            if (msg == OpenSettingsMessage)
            {
                TrayIcon self = FromHandle(hWnd);
                if (self != null) self.InvokeSettings();
                return IntPtr.Zero;
            }
            if (msg == Native.WM_TIMER && wParam == RetryTimerId)
            {
                TrayIcon self = FromHandle(hWnd);
                if (self != null && !self.disposed)
                {
                    Native.KillTimer(hWnd, RetryTimerId);
                    if (!self.added)
                    {
                        self.retries++;
                        self.AddIcon();
                        if (self.added)
                        {
                            DebugLog.WriteAlways("tray icon appeared after " + self.retries + " retry(s)");
                        }
                        else
                        {
                            self.ScheduleRetry();
                            if (self.retries >= MaxRetries)
                            {
                                DebugLog.WriteAlways("tray icon still missing after " + self.retries + " retries; giving up");
                            }
                        }
                    }
                }
                return IntPtr.Zero;
            }
            if (taskbarCreatedMessage != 0 && msg == taskbarCreatedMessage)
            {
                TrayIcon self = FromHandle(hWnd);
                if (self != null)
                {
                    self.AddIcon();
                    if (!self.added) self.ScheduleRetry();
                }
                return IntPtr.Zero;
            }
            if (msg == Native.WM_DESTROY)
            {
                return IntPtr.Zero;
            }
            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private static System.Collections.Generic.List<TrayIcon> instances = new System.Collections.Generic.List<TrayIcon>();

        private static TrayIcon FromHandle(IntPtr hwnd)
        {
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i].hwnd == hwnd) return instances[i];
            }
            return null;
        }

        private void ShowMenu()
        {
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            IntPtr menu = Native.CreatePopupMenu();
            Native.AppendMenu(menu, Native.MF_STRING, CmdSettings, "设置");
            Native.AppendMenu(menu, Native.MF_SEPARATOR, 0, null);
            Native.AppendMenu(menu, Native.MF_STRING, CmdExit, "退出");
            Native.SetForegroundWindow(hwnd);
            int cmd = Native.TrackPopupMenu(menu, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, pt.X, pt.Y, 0, hwnd, IntPtr.Zero);
            Native.DestroyMenu(menu);
            Native.PostMessage(hwnd, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);
            if (cmd == (int)CmdSettings)
            {
                InvokeSettings();
            }
            else if (cmd == (int)CmdExit)
            {
                if (onExit != null) onExit();
            }
        }

        private void InvokeSettings()
        {
            if (onSettings != null) onSettings();
        }

        /// <summary>
        /// Tells an already running instance to show its settings window. Used by the second
        /// process of a double start, so the effect never runs twice.
        /// </summary>
        public static bool SignalExistingInstance()
        {
            IntPtr h = Native.FindWindow("SnowEffectTrayWindow", null);
            if (h == IntPtr.Zero) return false;
            Native.PostMessage(h, OpenSettingsMessage, IntPtr.Zero, IntPtr.Zero);
            return true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Native.NOTIFYICONDATA data = new Native.NOTIFYICONDATA();
            data.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATA));
            data.hWnd = hwnd;
            data.uID = TrayId;
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
            if (hIcon != IntPtr.Zero)
            {
                Native.DestroyIcon(hIcon);
                hIcon = IntPtr.Zero;
            }
            if (hwnd != IntPtr.Zero)
            {
                Native.DestroyWindow(hwnd);
                hwnd = IntPtr.Zero;
            }
            instances.Remove(this);
        }
    }
}
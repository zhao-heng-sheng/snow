using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SnowEffect
{
    /// <summary>离线合成的小钟琴与圣诞银铃，不依赖系统 Media 功能也可播放。</summary>
    public static class FestiveChimes
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);
        private const uint SND_ASYNC = 0x0001;
        private const uint SND_FILENAME = 0x00020000;
        private const uint SND_NODEFAULT = 0x0002;

        private static string Folder
        {
            get
            {
                // The distribution carries the small chimes next to the executable. Prefer
                // them over (optionally) generated copies so a read-only install still rings.
                string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "chimes");
                if (File.Exists(Path.Combine(bundled, "sleigh_bells_v1.wav"))) return bundled;
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnowEffect\\chimes");
                try { Directory.CreateDirectory(dir); } catch (Exception) { }
                return dir;
            }
        }

        /// <summary>六个上行再回落的钟琴音：驯鹿雪橇经过时叮当作响。</summary>
        public static void PlayJingle()
        {
            try
            {
                string path = Path.Combine(Folder, "sleigh_bells_v1.wav");
                if (!File.Exists(path)) WriteJingle(path);
                PlaySound(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
            }
            catch (Exception ex) { DebugLog.WriteAlways("jingle failed: " + ex.Message); }
        }

        /// <summary>拆开礼物时的三连亮音。</summary>
        public static void PlaySparkle()
        {
            try
            {
                string path = Path.Combine(Folder, "gift_sparkle_v1.wav");
                if (!File.Exists(path)) WriteSparkle(path);
                PlaySound(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
            }
            catch (Exception ex) { DebugLog.WriteAlways("sparkle failed: " + ex.Message); }
        }

        private static void WriteJingle(string path)
        {
            const int rate = 44100;
            const double length = 2.15;
            double[] hz = { 659.25, 659.25, 659.25, 698.46, 880.0, 783.99 };
            double[] at = { 0.00, 0.30, 0.60, 0.92, 1.24, 1.58 };
            double[] dur = { 0.26, 0.26, 0.34, 0.34, 0.36, 0.52 };
            double[] amp = { 0.82, 0.65, 0.92, 0.8, 0.9, 0.85 };
            int n = (int)(rate * length);
            float[] buf = new float[n];
            for (int k = 0; k < hz.Length; k++)
            {
                int start = (int)(at[k] * rate);
                int count = (int)(dur[k] * rate);
                for (int i = 0; i < count && start + i < n; i++)
                {
                    double t = i / (double)rate;
                    double attack = Math.Min(1.0, t / 0.008);
                    double decay = Math.Exp(-6.8 * t / dur[k]);
                    double p = 2 * Math.PI * hz[k] * t;
                    double bell = Math.Sin(p) + 0.36 * Math.Sin(2.03 * p) + 0.16 * Math.Sin(3.92 * p);
                    buf[start + i] += (float)(0.105 * attack * decay * bell * amp[k]);
                }
            }
            // 细小的雪橇银铃沙沙声。
            Random rnd = new Random(1225);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)rate;
                double env = Math.Pow(Math.Max(0.0, Math.Sin(t * 15.0 + Math.Sin(t * 4.1) * 2.0)), 14.0) * 0.008;
                buf[i] += (float)((rnd.NextDouble() * 2.0 - 1.0) * env);
            }
            WriteWav(path, buf, rate);
        }

        private static void WriteSparkle(string path)
        {
            const int rate = 44100;
            const double length = 1.25;
            double[] hz = { 1046.5, 1318.51, 1567.98, 2093.0 };
            double[] at = { 0.0, 0.075, 0.15, 0.25 };
            double[] dur = { 0.42, 0.42, 0.48, 0.85 };
            int n = (int)(rate * length);
            float[] buf = new float[n];
            for (int k = 0; k < hz.Length; k++)
            {
                int start = (int)(at[k] * rate);
                int count = (int)(dur[k] * rate);
                for (int i = 0; i < count && start + i < n; i++)
                {
                    double t = i / (double)rate;
                    double env = Math.Exp(-6.2 * t / dur[k]) * Math.Min(1.0, t / 0.006);
                    double p = 2 * Math.PI * hz[k] * t;
                    buf[start + i] += (float)(0.075 * env * (Math.Sin(p) + 0.3 * Math.Sin(2.71 * p)));
                }
            }
            WriteWav(path, buf, rate);
        }

        private static void WriteWav(string path, float[] mono, int rate)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                int dataBytes = mono.Length * 2;
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write(36 + dataBytes);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16);
                w.Write((short)1);
                w.Write((short)1);
                w.Write(rate);
                w.Write(rate * 2);
                w.Write((short)2);
                w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write(dataBytes);
                for (int i = 0; i < mono.Length; i++)
                {
                    double v = Math.Max(-1.0, Math.Min(1.0, mono[i]));
                    w.Write((short)(v * 32767.0));
                }
            }
        }
    }

    /// <summary>
    /// 圣诞八音盒：MCI 播放内置五首 CC-BY 4.0 曲目与用户导入的本地音频。
    /// 导入的 MP3 / M4A / WAV 放在 %APPDATA%\SnowEffect\Music，不联网。
    /// </summary>
    public static class HolidayPlayer
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern int mciSendString(string command, StringBuilder returnValue, int returnLength, IntPtr hwndCallback);

        private const string Alias = "snowtale_music_box";
        private static readonly List<string> tracks = new List<string>();
        private static int current = -1;
        private static bool opened;
        private static bool paused;
        private static bool initialized;
        private static int volume = 65;
        private static bool shuffle;
        private static string lastError = "";

        public static string LastError { get { return lastError; } }
        public static bool IsPaused { get { return paused; } }
        public static bool IsOpened { get { return opened; } }

        public static string BuiltinFolder
        {
            get
            {
                string exe = Path.GetDirectoryName(typeof(HolidayPlayer).Assembly.Location);
                return Path.Combine(exe, "music");
            }
        }

        public static string UserFolder
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnowEffect\\Music");
                try { Directory.CreateDirectory(dir); } catch (Exception) { }
                return dir;
            }
        }

        public static List<string> Tracks { get { return tracks; } }
        public static int CurrentIndex { get { return current; } }

        public static string CurrentTrackName
        {
            get
            {
                if (current < 0 || current >= tracks.Count) return "";
                return Path.GetFileNameWithoutExtension(tracks[current]);
            }
        }

        public static void Initialize(int volumePercent, bool useShuffle)
        {
            volume = Math.Max(0, Math.Min(100, volumePercent));
            shuffle = useShuffle;
            Refresh();
            initialized = true;
        }

        public static void Refresh()
        {
            string keep = CurrentTrackName;
            tracks.Clear();
            AddFolder(BuiltinFolder);
            AddFolder(UserFolder);
            if (keep.Length > 0)
            {
                for (int i = 0; i < tracks.Count; i++)
                {
                    if (string.Equals(Path.GetFileNameWithoutExtension(tracks[i]), keep, StringComparison.OrdinalIgnoreCase)) { current = i; break; }
                }
            }
            if (current >= tracks.Count) current = tracks.Count - 1;
        }

        private static void AddFolder(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                string[] files = Directory.GetFiles(dir);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    string ext = Path.GetExtension(files[i]).ToLowerInvariant();
                    if (ext == ".mp3" || ext == ".wav" || ext == ".m4a") tracks.Add(files[i]);
                }
            }
            catch (Exception ex) { DebugLog.WriteAlways("music scan failed: " + ex.Message); }
        }

        private static string Send(string command)
        {
            StringBuilder sb = new StringBuilder(256);
            int code = mciSendString(command, sb, sb.Capacity, IntPtr.Zero);
            if (code != 0) lastError = "MCI " + code.ToString(CultureInfo.InvariantCulture) + ": " + command;
            return sb.ToString();
        }

        private static void CloseOpened()
        {
            if (!opened) return;
            Send("stop " + Alias);
            Send("close " + Alias);
            opened = false;
            paused = false;
        }

        public static bool PlayCurrent()
        {
            if (tracks.Count == 0) Refresh();
            if (tracks.Count == 0) { lastError = "播放列表为空"; return false; }
            if (current < 0 || current >= tracks.Count) current = 0;
            CloseOpened();
            string path = Path.GetFullPath(tracks[current]);
            string open = "open \"" + path + "\" type mpegvideo alias " + Alias;
            int code = mciSendString(open, null, 0, IntPtr.Zero);
            if (code != 0)
            {
                // 部分 WAV 需要 waveaudio 设备类型。
                open = "open \"" + path + "\" type waveaudio alias " + Alias;
                code = mciSendString(open, null, 0, IntPtr.Zero);
            }
            if (code != 0) { lastError = "打开失败 " + Path.GetFileName(path) + " (MCI " + code + ")"; return false; }
            opened = true;
            paused = false;
            Send("setaudio " + Alias + " volume to " + (volume * 10).ToString(CultureInfo.InvariantCulture));
            int play = mciSendString("play " + Alias + " from 0", null, 0, IntPtr.Zero);
            if (play != 0) { lastError = "MCI play code " + play; CloseOpened(); return false; }
            DebugLog.Write("music playing: " + Path.GetFileName(path));
            return true;
        }

        public static bool Play()
        {
            if (!initialized) Initialize(volume, shuffle);
            if (opened && paused)
            {
                paused = false;
                Send("resume " + Alias);
                return true;
            }
            if (opened) { Send("stop " + Alias); CloseOpened(); }
            return PlayCurrent();
        }

        public static void Stop()
        {
            CloseOpened();
        }

        public static void Pause()
        {
            if (!opened || paused) return;
            Send("pause " + Alias);
            paused = true;
        }

        public static void Next()
        {
            if (tracks.Count == 0) Refresh();
            if (tracks.Count == 0) return;
            if (shuffle && tracks.Count > 1)
            {
                Random rnd = new Random(unchecked(Environment.TickCount * 31 + current));
                int n = current;
                for (int guard = 0; guard < 8 && n == current; guard++) n = rnd.Next(tracks.Count);
                current = n;
            }
            else current = (current + 1 + tracks.Count) % tracks.Count;
            PlayCurrent();
        }

        public static void Previous()
        {
            if (tracks.Count == 0) return;
            current = (current - 1 + tracks.Count) % tracks.Count;
            PlayCurrent();
        }

        public static void SetVolume(int percent)
        {
            volume = Math.Max(0, Math.Min(100, percent));
            if (opened) Send("setaudio " + Alias + " volume to " + (volume * 10).ToString(CultureInfo.InvariantCulture));
        }

        public static void SetShuffle(bool on) { shuffle = on; }

        /// <summary>每帧轻量调用：MCI 报告 stopped 时自动续播下一首。</summary>
        public static void Update()
        {
            if (!opened || paused) return;
            string mode = Send("status " + Alias + " mode");
            if (!string.IsNullOrEmpty(mode) && mode.Trim() == "stopped")
            {
                Next();
            }
        }

        public static void Shutdown()
        {
            CloseOpened();
            initialized = false;
        }
    }
}

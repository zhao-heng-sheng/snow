using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SnowEffect
{
    /// <summary>
    /// 雪夜童话（SnowTale 风格桌面乐园）的可调参数。
    /// 独立保存在用户配置目录，旧版下雪设置的字段与含义保持不变。
    /// </summary>
    public sealed class FestiveSettings
    {
        public bool Enabled = true;

        // 飘雪与天幕
        public double WindBias = 0.0;          // -1 左风 ... +1 右风
        public bool SnowOnWindows = true;
        public bool SnowOnTaskbar = true;

        // 滚雪球、雪人与礼物
        public bool SnowballsEnabled = true;
        public bool GiftsEnabled = true;
        public bool FootprintsEnabled = true;

        // 六位伙伴：狗、企鹅、驯鹿、姜饼人、北极熊、小精灵
        public bool BuddiesEnabled = true;
        public int[] BuddyCounts = new int[] { 1, 1, 1, 1, 1, 1 };

        // 圣诞树与顶部彩灯
        public bool TreesEnabled = true;
        public int TreePlacement = 0;          // 0 屏幕底部两侧 / 1 底部成排 / 2 两侧加云杉列
        public bool GarlandsEnabled = true;
        public int GarlandPreset = 0;          // 0 经典 / 1 暖光 / 2 冰晶 / 3 糖果
        public double GarlandTwinkle = 0.45;   // 0 呼吸 ... 1 快闪

        // 铲雪车
        public bool PlowEnabled = true;
        public int PlowStyle = 0;              // 0 经典黄 / 1 圣诞红 / 2 姜饼糖 / 3 冰晶雪
        public double PlowSpeed = 1.0;         // 0.5 ... 2.2
        public double PlowInterval = 180.0;    // 0 关闭定时；秒
        public bool PlowAutoOnFull = true;

        // 驯鹿与圣诞老人
        public bool ReindeerEnabled = true;
        public double ReindeerInterval = 150.0;
        public bool SantaWithReindeer = true;
        public bool Jingle = true;

        // 八音盒
        public bool MusicEnabled = false;
        public int MusicVolume = 65;
        public bool MusicShuffle = false;

        // 屏保（0 = 仅手动）
        public double ScreensaverIdleSeconds = 0.0;

        // 额外趣味：极光天幕、雪夜烟花、流星许愿
        public bool AuroraEnabled = true;
        public bool FireworksEnabled = true;
        public bool MeteorsEnabled = true;

        public FestiveSettings Clone()
        {
            FestiveSettings c = (FestiveSettings)MemberwiseClone();
            c.BuddyCounts = new int[BuddyCounts.Length];
            Array.Copy(BuddyCounts, c.BuddyCounts, BuddyCounts.Length);
            return c;
        }

        public static string ConfigPath
        {
            get
            {
                string testDir = Environment.GetEnvironmentVariable("SNOW_CONFIG_DIR");
                if (!string.IsNullOrEmpty(testDir)) return Path.Combine(testDir, "festive.ini");
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnowEffect");
                return Path.Combine(dir, "festive.ini");
            }
        }

        public static FestiveSettings Load()
        {
            FestiveSettings s = new FestiveSettings();
            try
            {
                if (!File.Exists(ConfigPath)) return s;
                string[] lines = File.ReadAllLines(ConfigPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    s.Set(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim());
                }
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("festive settings load failed: " + ex.Message);
            }
            s.Normalize();
            return s;
        }

        public void Save()
        {
            try
            {
                Normalize();
                string dir = Path.GetDirectoryName(ConfigPath);
                Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 雪夜童话配置（UTF-8）");
                Write(sb, "Enabled", Enabled);
                Write(sb, "WindBias", WindBias);
                Write(sb, "SnowOnWindows", SnowOnWindows);
                Write(sb, "SnowOnTaskbar", SnowOnTaskbar);
                Write(sb, "SnowballsEnabled", SnowballsEnabled);
                Write(sb, "GiftsEnabled", GiftsEnabled);
                Write(sb, "FootprintsEnabled", FootprintsEnabled);
                Write(sb, "BuddiesEnabled", BuddiesEnabled);
                sb.AppendLine("BuddyCounts=" + string.Join(",", Array.ConvertAll(BuddyCounts, delegate(int v) { return v.ToString(CultureInfo.InvariantCulture); })));
                Write(sb, "TreesEnabled", TreesEnabled);
                Write(sb, "TreePlacement", TreePlacement);
                Write(sb, "GarlandsEnabled", GarlandsEnabled);
                Write(sb, "GarlandPreset", GarlandPreset);
                Write(sb, "GarlandTwinkle", GarlandTwinkle);
                Write(sb, "PlowEnabled", PlowEnabled);
                Write(sb, "PlowStyle", PlowStyle);
                Write(sb, "PlowSpeed", PlowSpeed);
                Write(sb, "PlowInterval", PlowInterval);
                Write(sb, "PlowAutoOnFull", PlowAutoOnFull);
                Write(sb, "ReindeerEnabled", ReindeerEnabled);
                Write(sb, "ReindeerInterval", ReindeerInterval);
                Write(sb, "SantaWithReindeer", SantaWithReindeer);
                Write(sb, "Jingle", Jingle);
                Write(sb, "MusicEnabled", MusicEnabled);
                Write(sb, "MusicVolume", MusicVolume);
                Write(sb, "MusicShuffle", MusicShuffle);
                Write(sb, "ScreensaverIdleSeconds", ScreensaverIdleSeconds);
                Write(sb, "AuroraEnabled", AuroraEnabled);
                Write(sb, "FireworksEnabled", FireworksEnabled);
                Write(sb, "MeteorsEnabled", MeteorsEnabled);
                File.WriteAllText(ConfigPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("festive settings save failed: " + ex.Message);
            }
        }

        private static void Write(StringBuilder sb, string key, bool v) { sb.AppendLine(key + "=" + (v ? "1" : "0")); }
        private static void Write(StringBuilder sb, string key, int v) { sb.AppendLine(key + "=" + v.ToString(CultureInfo.InvariantCulture)); }
        private static void Write(StringBuilder sb, string key, double v) { sb.AppendLine(key + "=" + v.ToString("0.###", CultureInfo.InvariantCulture)); }

        private void Set(string key, string value)
        {
            double d;
            int n;
            bool b = value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
            bool hasD = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            bool hasN = int.TryParse(value, out n);
            switch (key)
            {
                case "Enabled": Enabled = b; break;
                case "WindBias": if (hasD) WindBias = d; break;
                case "SnowOnWindows": SnowOnWindows = b; break;
                case "SnowOnTaskbar": SnowOnTaskbar = b; break;
                case "SnowballsEnabled": SnowballsEnabled = b; break;
                case "GiftsEnabled": GiftsEnabled = b; break;
                case "FootprintsEnabled": FootprintsEnabled = b; break;
                case "BuddiesEnabled": BuddiesEnabled = b; break;
                case "BuddyCounts":
                    string[] parts = value.Split(',');
                    for (int i = 0; i < 6; i++)
                    {
                        int c = 0;
                        if (i < parts.Length) int.TryParse(parts[i], out c);
                        BuddyCounts[i] = Math.Max(0, Math.Min(3, c));
                    }
                    break;
                case "TreesEnabled": TreesEnabled = b; break;
                case "TreePlacement": if (hasN) TreePlacement = n; break;
                case "GarlandsEnabled": GarlandsEnabled = b; break;
                case "GarlandPreset": if (hasN) GarlandPreset = n; break;
                case "GarlandTwinkle": if (hasD) GarlandTwinkle = d; break;
                case "PlowEnabled": PlowEnabled = b; break;
                case "PlowStyle": if (hasN) PlowStyle = n; break;
                case "PlowSpeed": if (hasD) PlowSpeed = d; break;
                case "PlowInterval": if (hasD) PlowInterval = d; break;
                case "PlowAutoOnFull": PlowAutoOnFull = b; break;
                case "ReindeerEnabled": ReindeerEnabled = b; break;
                case "ReindeerInterval": if (hasD) ReindeerInterval = d; break;
                case "SantaWithReindeer": SantaWithReindeer = b; break;
                case "Jingle": Jingle = b; break;
                case "MusicEnabled": MusicEnabled = b; break;
                case "MusicVolume": if (hasN) MusicVolume = n; break;
                case "MusicShuffle": MusicShuffle = b; break;
                case "ScreensaverIdleSeconds": if (hasD) ScreensaverIdleSeconds = d; break;
                case "AuroraEnabled": AuroraEnabled = b; break;
                case "FireworksEnabled": FireworksEnabled = b; break;
                case "MeteorsEnabled": MeteorsEnabled = b; break;
            }
        }

        public void Normalize()
        {
            WindBias = Clamp(WindBias, -1.0, 1.0);
            if (BuddyCounts == null || BuddyCounts.Length != 6) BuddyCounts = new int[] { 1, 1, 1, 1, 1, 1 };
            for (int i = 0; i < 6; i++) BuddyCounts[i] = Math.Max(0, Math.Min(3, BuddyCounts[i]));
            TreePlacement = Math.Max(0, Math.Min(2, TreePlacement));
            GarlandPreset = Math.Max(0, Math.Min(3, GarlandPreset));
            GarlandTwinkle = Clamp(GarlandTwinkle, 0.0, 1.0);
            PlowStyle = Math.Max(0, Math.Min(3, PlowStyle));
            PlowSpeed = Clamp(PlowSpeed, 0.5, 2.2);
            if (PlowInterval < 0) PlowInterval = 0;
            MusicVolume = Math.Max(0, Math.Min(100, MusicVolume));
            if (ReindeerInterval < 20) ReindeerInterval = 20;
            if (ScreensaverIdleSeconds < 0) ScreensaverIdleSeconds = 0;
        }

        public int TreeCount
        {
            get { return TreePlacement == 0 ? 2 : (TreePlacement == 1 ? 3 : 5); }
        }

        private static double Clamp(double v, double a, double b)
        {
            return v < a ? a : (v > b ? b : v);
        }
    }
}

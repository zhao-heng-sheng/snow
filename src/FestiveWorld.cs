using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SnowEffect
{
    /// <summary>
    /// 《雪夜童话》的离线玩法世界。它只计算位置、状态和粒子，不直接触碰 GPU；
    /// FestiveRenderer 每帧按这里的模型画成圆润的小插画。所有状态机都在本机运行。
    /// </summary>
    public sealed class FestiveWorld
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;
        private const double Gravity = 900.0;
        // 仅用于离线验收屏保画面与帧耗：正常运行时始终由 Windows 的最后输入时间决定。
        private static readonly bool ForceCabinPreview = Environment.GetEnvironmentVariable("SNOW_CABIN_PREVIEW") == "1";

        public readonly SnowEngine Engine;
        public FestiveSettings Settings;
        public double Width, Height, Time;
        public double MouseX, MouseY, MouseVX, MouseVY;
        public bool PointerInside, PointerDown;
        /// <summary>长时间没有键盘鼠标输入时进入的木屋屏保；任何输入到来即退出。</summary>
        public bool CabinScreenSaverActive;
        public double IdleSeconds;
        public readonly Random Rng;

        public readonly List<ChristmasTree> Trees = new List<ChristmasTree>();
        public readonly List<GarlandBulb> Bulbs = new List<GarlandBulb>();
        public readonly List<SnowBuddy> Buddies = new List<SnowBuddy>();
        public readonly List<SnowBall> Balls = new List<SnowBall>();
        public readonly List<SnowMan> Snowmen = new List<SnowMan>();
        public readonly List<DroppedGift> DroppedGifts = new List<DroppedGift>();
        public readonly List<FxParticle> Particles = new List<FxParticle>();
        public readonly List<SnowballShot> Shots = new List<SnowballShot>();
        public readonly List<ToyCannon> Cannons = new List<ToyCannon>();
        public readonly List<Footprint> Footprints = new List<Footprint>();
        public readonly List<FireworkBurst> Fireworks = new List<FireworkBurst>();
        public readonly List<WishingStar> Meteors = new List<WishingStar>();
        public readonly List<ToastNote> Toasts = new List<ToastNote>();
        public readonly SnowPlow Plow = new SnowPlow();
        public readonly SleighState Sleigh = new SleighState();

        public int GiftsOpened, SnowmenBuilt, SnowballsThrown, PlowTrips, BuddiesPoked;
        public double LastCelebrateTime = -100;

        private double lastMouseX, lastMouseY;
        private bool prevLeft, prevRight, mouseInitialized;
        private int nextGiftId = 1;
        private SnowBuddy grabbedBuddy;
        private SnowBall grabbedBall;
        private double rollDistance;
        private double plowTimer;
        private double nextReindeerTime;
        private double nextFireworkTime;
        private double nextMeteorTime;
        private double nextLadderTime;
        private double nextAutoCannonTime;
        private double nextSleighJingle;

        public FestiveWorld(SnowEngine engine, double width, double height, FestiveSettings settings, int seed)
        {
            Engine = engine;
            Width = width;
            Height = height;
            Rng = new Random(seed);
            Settings = settings != null ? settings.Clone() : new FestiveSettings();
            nextReindeerTime = Math.Min(12.0, Settings.ReindeerInterval);
            nextFireworkTime = 9.0 + Rng.NextDouble() * 8.0;
            nextMeteorTime = 3.0 + Rng.NextDouble() * 5.0;
            nextLadderTime = 24.0 + Rng.NextDouble() * 16.0;
            nextAutoCannonTime = 11.0 + Rng.NextDouble() * 9.0;
            RebuildTrees();
            RebuildBulbs();
            RebuildBuddies();
        }

        // ------------------------------------------------------------------ settings / geometry
        public void Resize(double width, double height)
        {
            if (width < 100 || height < 100) return;
            Width = width;
            Height = height;
            RebuildTrees();
            RebuildBulbs();
            // 伙伴保持身份，放回新屏幕的地面。
            for (int i = 0; i < Buddies.Count; i++)
            {
                SnowBuddy b = Buddies[i];
                b.X = Math.Max(24, Math.Min(Width - 24, b.X));
                if (b.State <= 2) b.Y = GroundSurfaceY(b.X) + 0.5;
            }
        }

        public void ApplySettings(FestiveSettings next)
        {
            if (next == null) return;
            FestiveSettings old = Settings;
            Settings = next.Clone();
            bool treesChanged = old.Enabled != Settings.Enabled || old.TreesEnabled != Settings.TreesEnabled || old.TreePlacement != Settings.TreePlacement;
            bool buddiesChanged = old.BuddiesEnabled != Settings.BuddiesEnabled;
            if (!buddiesChanged)
            {
                for (int i = 0; i < 6; i++)
                    if (old.BuddyCounts[i] != Settings.BuddyCounts[i]) buddiesChanged = true;
            }
            bool bulbsChanged = old.GarlandsEnabled != Settings.GarlandsEnabled || old.GarlandPreset != Settings.GarlandPreset;
            if (treesChanged) RebuildTrees();
            if (buddiesChanged)
            {
                grabbedBuddy = null;
                RebuildBuddies();
            }
            if (bulbsChanged) RebuildBulbs();
            if (Plow.Active) Plow.Style = Settings.PlowStyle;
            if (!Settings.ReindeerEnabled && Sleigh.Active)
            {
                Sleigh.Active = false;
                nextReindeerTime = Math.Max(12.0, Settings.ReindeerInterval);
            }
            if (!Settings.MeteorsEnabled) Meteors.Clear();
            if (!Settings.FireworksEnabled) Fireworks.Clear();
            if (!Settings.SnowballsEnabled)
            {
                grabbedBall = null;
                Balls.Clear();
                Shots.Clear();
                Cannons.Clear();
                Snowmen.Clear();
                SnowmenBuilt = 0;
            }
            if (!Settings.Enabled)
            {
                for (int i = 0; i < Balls.Count; i++) Balls[i].Held = false;
                for (int i = 0; i < Buddies.Count; i++) { Buddies[i].Dragged = false; if (Buddies[i].State == 3) Buddies[i].State = 0; }
                grabbedBall = null;
                grabbedBuddy = null;
            }
            if (Settings.ReindeerInterval < 20) Settings.ReindeerInterval = 20;
            if (nextSleighJingle < 0) nextSleighJingle = 0;
        }

        /// <summary>地面上某 x 处旧版雪层画出的顶面 Y（逻辑 DIP）。</summary>
        public double GroundSurfaceY(double x)
        {
            if (Engine == null || Engine.SnowHeight == null || Engine.SnowHeight.Length == 0) return Height;
            if (!Engine.AllowGroundSnow) return Height;
            int n = Engine.SnowHeight.Length;
            int idx = (int)Math.Floor(x / SnowEngine.SPACING);
            if (idx < 0) idx = 0;
            if (idx >= n) idx = n - 1;
            double h;
            try { h = Engine.GetVis(idx); }
            catch (Exception) { h = 0; }
            if (double.IsNaN(h) || h < 0) h = 0;
            if (h > 100) h = 100;
            return Height - h;
        }

        private double TreeBaseY(double x)
        {
            double snow = Height - GroundSurfaceY(x);
            return Height - Math.Min(14.0, snow * 0.35) + 2.0;
        }

        public double GroundFullness()
        {
            if (Engine == null || Engine.SnowHeight == null || Engine.SnowHeight.Length == 0) return 0;
            if (!Engine.AllowGroundSnow) return 0;
            int n = Engine.SnowHeight.Length;
            double sum = 0;
            int samples = 32;
            for (int i = 0; i < samples; i++)
            {
                int idx = (int)((i + 0.5) / samples * n);
                if (idx >= n) idx = n - 1;
                double v;
                try { v = Engine.GetVis(idx); }
                catch (Exception) { v = 0; }
                if (double.IsNaN(v) || v < 0) v = 0;
                sum += Math.Min(v, 70.0);
            }
            double full = sum / samples / 52.0;
            return Math.Max(0, Math.Min(1, full));
        }

        public void GiftAnchor(ChristmasTree tree, TreeGift g, out double x, out double y)
        {
            double h = tree.Height * tree.Growth;
            y = tree.BaseY - h * (0.18 + 0.145 * g.Tier);
            double half = h * (0.065 + 0.060 * g.Tier);
            x = tree.BaseX + g.Side * half;
        }

        // ------------------------------------------------------------------ scene builders
        private void RebuildTrees()
        {
            Trees.Clear();
            if (!Settings.Enabled || !Settings.TreesEnabled) return;
            int count = Settings.TreeCount;
            double big = Math.Max(165.0, Math.Min(345.0, Height * 0.30));
            if (count <= 2)
            {
                AddTree(Math.Max(74, Width * 0.045), big, 0);
                AddTree(Width - Math.Max(74, Width * 0.045), big * 0.95, 0);
            }
            else if (count == 3)
            {
                AddTree(Math.Max(74, Width * 0.045), big, 0);
                AddTree(Width - Math.Max(74, Width * 0.045), big * 0.96, 0);
                AddTree(Width * 0.52, Math.Max(105, big * 0.47), 1);
            }
            else
            {
                AddTree(Math.Max(66, Width * 0.036), big, 0);
                AddTree(Width - Math.Max(66, Width * 0.036), big * 0.97, 0);
                AddTree(Width * 0.23, Math.Max(95, big * 0.43), 1);
                AddTree(Width * 0.50, Math.Max(110, big * 0.52), 1);
                AddTree(Width * 0.77, Math.Max(95, big * 0.44), 1);
            }
        }

        private void AddTree(double x, double height, int layout)
        {
            ChristmasTree t = new ChristmasTree();
            t.BaseX = x;
            t.BaseY = TreeBaseY(x);
            t.Height = height;
            t.Growth = 0.42;
            t.TargetGrowth = 1.0;
            t.Phase = Rng.NextDouble() * 6.28;
            t.Layout = layout;
            Trees.Add(t);
        }

        private void RebuildBulbs()
        {
            Bulbs.Clear();
            if (!Settings.Enabled || !Settings.GarlandsEnabled) return;
            int swags = Width > 900 ? 3 : 2;
            double sw = Width / swags;
            int per = Math.Max(8, (int)(Width / (swags * 42.0)));
            int total = 0;
            for (int s = 0; s < swags; s++)
            {
                double ax = s * sw;
                for (int j = 0; j < per; j++)
                {
                    double u = (j + 0.55) / (per + 0.1);
                    GarlandBulb b = new GarlandBulb();
                    b.Swag = s;
                    double sag = 30.0 + (s % 2) * 9.0 + (s == swags - 1 ? -5 : 0);
                    b.X = ax + sw * u;
                    b.Y = 12.0 + sag * Math.Sin(Math.PI * u) + Math.Sin(u * Math.PI * 3.0 + s) * 2.5;
                    b.SwayPhase = Rng.NextDouble() * 6.28;
                    b.TwinklePhase = Rng.NextDouble() * 6.28;
                    b.Size = 4.0 + Rng.NextDouble() * 1.5;
                    b.ColorIndex = total;
                    Bulbs.Add(b);
                    total++;
                }
            }
        }

        private void RebuildBuddies()
        {
            Buddies.Clear();
            if (!Settings.Enabled || !Settings.BuddiesEnabled) return;
            int id = 1;
            for (int kind = 0; kind < 6; kind++)
            {
                int count = Math.Max(0, Math.Min(3, Settings.BuddyCounts[kind]));
                for (int j = 0; j < count; j++)
                {
                    SnowBuddy b = new SnowBuddy();
                    b.Id = id++;
                    b.Kind = kind;
                    b.Scale = 0.92 + Rng.NextDouble() * 0.16;
                    double span = Width * 0.72;
                    b.X = Width * 0.14 + Rng.NextDouble() * span;
                    if (Trees.Count > 0)
                    {
                        // 别让新伙伴卡在树干里。
                        for (int k = 0; k < Trees.Count; k++)
                        {
                            double tx = Trees[k].BaseX;
                            double half = Trees[k].Height * Trees[k].Growth * 0.22;
                            if (Math.Abs(b.X - tx) < half + 16) b.X = tx + (b.X >= tx ? half + 26 : -half - 26);
                        }
                        if (b.X < 28) b.X = 28;
                        if (b.X > Width - 28) b.X = Width - 28;
                    }
                    b.TargetX = b.X;
                    b.Y = GroundSurfaceY(b.X) + 0.5;
                    b.LastStepX = b.X;
                    b.Facing = Rng.NextDouble() < 0.5 ? -1 : 1;
                    b.State = 1;
                    b.StateTimer = 0.4 + Rng.NextDouble() * 2.5;
                    b.NextAction = 2.0 + Rng.NextDouble() * 6.0;
                    b.ThrowCooldown = 3.0 + Rng.NextDouble() * 8.0;
                    Buddies.Add(b);
                }
            }
        }

        // ------------------------------------------------------------------ mouse entry
        public void Update(double dt, double mouseX, double mouseY, bool pointerInside, bool allowInput)
        {
            if (dt <= 0) return;
            if (dt > 0.05) dt = 0.05;
            Time += dt;
            MouseX = mouseX;
            MouseY = mouseY;
            PointerInside = pointerInside;
            if (!mouseInitialized)
            {
                lastMouseX = mouseX;
                lastMouseY = mouseY;
                mouseInitialized = true;
            }
            double rawVX = (mouseX - lastMouseX) / dt;
            double rawVY = (mouseY - lastMouseY) / dt;
            rawVX = Clamp(rawVX, -3600, 3600);
            rawVY = Clamp(rawVY, -3600, 3600);
            MouseVX = MouseVX * 0.48 + rawVX * 0.52;
            MouseVY = MouseVY * 0.48 + rawVY * 0.52;
            lastMouseX = mouseX;
            lastMouseY = mouseY;

            // 会话空闲计时只读 Windows 的最后输入时间，不安装钩子、不记录任何按键。
            LASTINPUTINFO input = new LASTINPUTINFO();
            input.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (GetLastInputInfo(ref input))
            {
                IdleSeconds = unchecked((uint)Environment.TickCount - input.dwTime) / 1000.0;
                CabinScreenSaverActive = Settings.Enabled &&
                    (ForceCabinPreview || (Settings.ScreensaverIdleSeconds > 0 && IdleSeconds >= Settings.ScreensaverIdleSeconds));
            }
            else
            {
                IdleSeconds = 0;
                CabinScreenSaverActive = false;
            }

            bool left = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
            bool right = (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0;
            PointerDown = left;
            bool leftPressed = left && !prevLeft;
            bool leftReleased = !left && prevLeft;
            bool rightPressed = right && !prevRight;

            if (!Settings.Enabled)
            {
                // 关闭时优雅收尾：把正拿着的东西放下，避免下次打开悬空。
                if (grabbedBuddy != null) { grabbedBuddy.Dragged = false; grabbedBuddy.State = 0; grabbedBuddy = null; }
                if (grabbedBall != null) { grabbedBall.Held = false; grabbedBall = null; }
                prevLeft = left; prevRight = right;
                return;
            }

            if (leftPressed && allowInput && pointerInside) OnMouseDown(mouseX, mouseY);
            if (leftReleased)
            {
                if (grabbedBuddy != null) ReleaseBuddy(mouseX, mouseY);
                else if (grabbedBall != null) ReleaseBall(mouseX, mouseY);
            }
            if (rightPressed && allowInput && pointerInside) RightClick(mouseX, mouseY);
            prevLeft = left;
            prevRight = right;

            UpdateTrees(dt);
            UpdateBuddies(dt);
            UpdateBalls(dt);
            UpdateShots(dt);
            UpdateCannons(dt);
            UpdateDroppedGifts(dt);
            UpdateSnowmen(dt);
            UpdateParticles(dt);
            UpdatePlow(dt);
            UpdateSleigh(dt);
            UpdateAmbientEvents(dt);
            UpdateToasts(dt);
            if (Footprints.Count > 120) Footprints.RemoveRange(0, Footprints.Count - 120);
        }

        private void OnMouseDown(double mx, double my)
        {
            // 抓住正从天上划过的流星。
            for (int i = Meteors.Count - 1; Settings.MeteorsEnabled && i >= 0; i--)
            {
                WishingStar s = Meteors[i];
                if (Dist(mx, my, s.X, s.Y) < 28 + s.Size)
                {
                    SpawnSparkles(s.X, s.Y, 18, 3);
                    AddParticle(1, s.X, s.Y, 0, -10, 1.8, 20, 3, -25, 10, 1.0);
                    ShowToast("流星听见了你的愿望 ✦", "愿这个冬天，总有一盏灯为你亮着。", 3);
                    if (Settings.Jingle) FestiveChimes.PlaySparkle();
                    Meteors.RemoveAt(i);
                    return;
                }
            }

            for (int t = 0; Settings.GiftsEnabled && t < Trees.Count; t++)
            {
                ChristmasTree tree = Trees[t];
                for (int i = tree.Gifts.Count - 1; i >= 0; i--)
                {
                    TreeGift g = tree.Gifts[i];
                    if (g.Unwrapped) continue;
                    double gx, gy;
                    GiftAnchor(tree, g, out gx, out gy);
                    gx += g.Swing * 6.0;
                    if (Dist(mx, my, gx, gy) < 16.0 * g.Scale)
                    {
                        UnwrapTreeGift(tree, g);
                        return;
                    }
                }
            }
            for (int i = DroppedGifts.Count - 1; Settings.GiftsEnabled && i >= 0; i--)
            {
                DroppedGift g = DroppedGifts[i];
                if (g.Opened) continue;
                if (Dist(mx, my, g.X, g.Y) < 23 * g.Scale && g.Y - my < 40)
                {
                    OpenDroppedGift(g);
                    return;
                }
            }
            for (int i = Snowmen.Count - 1; Settings.SnowballsEnabled && i >= 0; i--)
            {
                SnowMan s = Snowmen[i];
                if (s.Dying) continue;
                double left = s.X - s.Size * 0.76;
                double right = s.X + s.Size * 0.76;
                double top = s.BaseY - s.Size * 3.15;
                if (mx >= left && mx <= right && my >= top && my <= s.BaseY + 4)
                {
                    s.Wobble = 1.0;
                    s.Hop = 1.0;
                    SpawnSparkles(s.X, s.BaseY - s.Size * 2.7, 10, 3);
                    AddParticle(3, s.X + 12, s.BaseY - s.Size * 3.1, 16, -34, 1.4, 13, Rng.Next(10), -24, 0.6, 2);
                    return;
                }
            }
            int bestBuddy = -1;
            double bestD = 1e9;
            for (int i = Buddies.Count - 1; i >= 0; i--)
            {
                SnowBuddy b = Buddies[i];
                if (b.Dragged) continue;
                if (mx > b.X - 23 * b.Scale && mx < b.X + 23 * b.Scale && my > b.Y - 43 * b.Scale && my < b.Y + 7 * b.Scale)
                {
                    double d = Dist(mx, my, b.X, b.Y - 18 * b.Scale);
                    if (d < bestD) { bestD = d; bestBuddy = i; }
                }
            }
            if (bestBuddy >= 0)
            {
                SnowBuddy b = Buddies[bestBuddy];
                grabbedBuddy = b;
                b.Dragged = true;
                b.State = 3;
                b.DragOffsetX = b.X - mx;
                b.DragOffsetY = b.Y - my;
                b.DragTargetX = b.X;
                b.DragTargetY = b.Y;
                b.DragSpin = 0;
                b.ReactionTimer = 0;
                b.ThrowTimer = 0;
                BuddiesPoked++;
                b.VX = 0; b.VY = 0;
                b.Parachute = false;
                return;
            }

            SnowBall picked = null;
            double pickD = 1e9;
            for (int i = Balls.Count - 1; Settings.SnowballsEnabled && i >= 0; i--)
            {
                SnowBall ball = Balls[i];
                double d = Dist(mx, my, ball.X, ball.Y);
                if (d <= ball.R + 12 && d < pickD) { pickD = d; picked = ball; }
            }
            if (picked != null && Settings.SnowballsEnabled)
            {
                grabbedBall = picked;
                picked.Held = true;
                picked.Grounded = false;
                picked.VX = 0; picked.VY = 0;
                picked.Trauma = 0;
                grabbedBall.DragOffsetX = picked.X - mx;
                grabbedBall.DragOffsetY = picked.Y - my;
                return;
            }

            for (int i = 0; i < Buddies.Count; i++)
            {
                SnowBuddy b = Buddies[i];
                if (b.State == 3 || b.State == 4 || b.State == 5 || b.State == 6) continue;
                if (mx > b.X - 22 && mx < b.X + 22 && my > GroundSurfaceY(mx) - 150 && my <= Height + 8)
                {
                    // 在伙伴脚边雪地上按住，就可以开始滚雪球。
                    break;
                }
            }

            // 点在圣诞树树冠上：整棵树开心地抖一抖，挂饰一起摇晃。
            for (int t = 0; t < Trees.Count; t++)
            {
                ChristmasTree tree = Trees[t];
                double top = tree.BaseY - tree.Height * tree.Growth;
                if (my >= top - 6 && my <= tree.BaseY + 4 && Math.Abs(mx - tree.BaseX) <= (my - top) * 0.36 + 8)
                {
                    tree.Shake = 1.0;
                    SpawnSparkles(mx, my, 6, 3);
                    SpawnSnowPuff(mx, my, 3, 22);
                    return;
                }
            }

            double surf = GroundSurfaceY(mx);
            if (Settings.SnowballsEnabled && my >= surf - 150 && my <= Height + 20)
            {
                SnowBall ball = new SnowBall();
                ball.R = 7.5;
                ball.X = mx;
                ball.Y = Math.Min(surf - ball.R, my + ball.R * 0.4);
                if (ball.Y > surf - ball.R) ball.Y = surf - ball.R;
                ball.Held = true;
                ball.Grounded = true;
                ball.Seed = Rng.NextDouble() * 6.28;
                ball.DragOffsetX = 0;
                ball.DragOffsetY = -ball.R;
                grabbedBall = ball;
                rollDistance = 0;
                Balls.Add(ball);
            }
        }

        private void RightClick(double mx, double my)
        {
            if (!Settings.SnowballsEnabled) return;
            // 右键在雪地上放下一门会自己开火的小雪球炮，纯属桌面小玩具。
            if (Cannons.Count >= 3) Cannons.RemoveAt(0);
            double surf = GroundSurfaceY(mx);
            ToyCannon c = new ToyCannon();
            c.X = mx;
            c.Y = surf;
            c.Facing = mx < Width * 0.5 ? 1 : -1;
            c.Angle = -1.0 - Rng.NextDouble() * 0.2;
            c.ShotsLeft = 6;
            c.Cooldown = 0.15;
            c.Life = 7.5;
            c.Style = Rng.Next(4);
            c.Scale = 1.0;
            c.Recoil = 0;
            Cannons.Add(c);
            SpawnSparkles(mx, surf - 20, 8, 2);
        }

        private void UnwrapTreeGift(ChristmasTree tree, TreeGift g)
        {
            double gx, gy;
            GiftAnchor(tree, g, out gx, out gy);
            g.Unwrapped = true;
            g.UnwrapAge = 0;
            tree.Shake = Math.Min(1.0, tree.Shake + 0.75);
            GiftsOpened++;
            SpawnGiftBurst(gx, gy + g.Swing * 6.0, g.ColorIndex);
            if (Settings.Jingle) FestiveChimes.PlaySparkle();
            Celebrate(gx, gy, 0);
        }

        private void OpenDroppedGift(DroppedGift g)
        {
            g.Opened = true;
            g.OpenAge = 0;
            GiftsOpened++;
            SpawnGiftBurst(g.X, g.Y - 4, g.ColorIndex);
            if (Settings.Jingle) FestiveChimes.PlaySparkle();
            Celebrate(g.X, g.Y, 1);
        }

        private void Celebrate(double x, double y, int source)
        {
            string[] titles = {
                "拆开礼物：一罐热可可 ☕", "拆开礼物：一条软软的围巾 🧣", "拆开礼物：会唱歌的小铃铛 🔔",
                "拆开礼物：姜饼小星星 ⭐", "拆开礼物：一颗橘子味的糖 🍬", "拆开礼物：一双毛茸茸的手套 🧤",
                "拆开礼物：一小袋雪花晶 ✦", "拆开礼物：写给你的冬日祝福 💌"
            };
            string[] subs = {
                "雪夜很长，刚好够做一个温暖的梦。", "把今天的小幸运挂在圣诞树上。",
                "叮当一声，好心情又增加了一点。", "愿你今晚的被窝和雪一样蓬松。",
                "甜味在舌尖化开，烦恼就融化了。", "把冰凉的手藏起来，把温暖留给自己。"
            };
            int k = GiftsOpened + source * 3;
            ShowToast(titles[k % titles.Length], subs[k % subs.Length], 2);
            if (Settings.FireworksEnabled && Time - LastCelebrateTime > 2.2)
            {
                SpawnFirework(Width * (0.28 + Rng.NextDouble() * 0.44), Height * (0.14 + Rng.NextDouble() * 0.16), Rng.Next(3));
                LastCelebrateTime = Time;
            }
        }

        // ------------------------------------------------------------------ trees / bulbs
        private void UpdateTrees(double dt)
        {
            for (int t = 0; t < Trees.Count; t++)
            {
                ChristmasTree tree = Trees[t];
                tree.BaseY += (TreeBaseY(tree.BaseX) - tree.BaseY) * Math.Min(1.0, dt * 1.4);
                tree.Growth = Math.Min(tree.TargetGrowth, tree.Growth + dt * 0.0062);
                tree.Shake *= (float)Math.Exp(-2.8 * dt);
                if (tree.Shake < 0.004) tree.Shake = 0;
                int maxGifts = tree.Layout == 0 ? 10 : 6;
                while (tree.Gifts.Count < maxGifts && tree.Growth >= 0.44 + tree.Gifts.Count * 0.05)
                {
                    TreeGift g = new TreeGift();
                    g.Id = nextGiftId++;
                    int n = tree.Gifts.Count;
                    // 从上往下，左右交替地挂，让礼物像被灯光一颗颗点亮。
                    g.Tier = 4 - (n % 5);
                    g.Side = (n % 4 < 2) ? -1 : 1;
                    if (n >= 5) g.Side = (n % 2 == 0) ? -1 : 1;
                    if (n >= 5) g.Tier = 3 - ((n - 5) % 2) * 2;
                    g.ColorIndex = (n + t * 2) % 7;
                    g.Scale = tree.Layout == 0 ? 1.0 : 0.84;
                    tree.Gifts.Add(g);
                }
                for (int i = 0; i < tree.Gifts.Count; i++)
                {
                    TreeGift g = tree.Gifts[i];
                    if (g.Unwrapped) g.UnwrapAge += dt;
                    double baseSwing = Math.Sin(Time * (1.6 + g.Id % 3 * 0.25) + g.Id * 1.3 + tree.Phase) * 0.055;
                    double shakeSwing = Math.Sin(Time * 15.0 + g.Id * 0.9 + g.Tier) * tree.Shake * 0.52;
                    g.Swing = baseSwing + shakeSwing;
                }
            }
        }

        // ------------------------------------------------------------------ snow buddies
        private void UpdateBuddies(double dt)
        {
            double surf;
            for (int i = Buddies.Count - 1; i >= 0; i--)
            {
                SnowBuddy b = Buddies[i];
                b.Hop = Math.Max(0, b.Hop - dt * 3.4);
                b.LandingSquash = Math.Max(0, b.LandingSquash - dt * 4.5);
                if (b.ReactionTimer > 0) b.ReactionTimer = Math.Max(0, b.ReactionTimer - dt);
                if (b.ThrowTimer > 0) b.ThrowTimer = Math.Max(0, b.ThrowTimer - dt);
                if (b.ThrowCooldown > 0) b.ThrowCooldown -= dt;
                b.NextAction -= dt;

                if (b.State == 3 || b.Dragged)
                {
                    if (grabbedBuddy != b) { b.Dragged = false; b.State = 4; b.Parachute = true; b.ParachuteOpen = 0; }
                    else
                    {
                        double tx = MouseX + b.DragOffsetX;
                        double ty = MouseY + b.DragOffsetY;
                        double px = b.X, py = b.Y;
                        b.X += (tx - b.X) * Math.Min(1.0, dt * 26.0);
                        b.Y += (ty - b.Y) * Math.Min(1.0, dt * 26.0);
                        b.VX = (b.X - px) / dt;
                        b.VY = (b.Y - py) / dt;
                        b.WalkPhase += dt * 21.0;
                        b.BodyLean = Clamp(b.VX / 650.0, -0.65, 0.65);
                        b.DragSpin += dt * Math.Abs(b.VX) * 0.008;
                        b.Facing = MouseVX >= 0 ? 1 : -1;
                        continue;
                    }
                }

                if (b.State == 4)
                {
                    double px = b.X;
                    if (b.Parachute)
                    {
                        b.ParachuteOpen = Math.Min(1.0, b.ParachuteOpen + dt * 4.2);
                        b.VY += 360.0 * dt;
                        double terminal = 62.0 * b.Scale;
                        if (b.VY > terminal) b.VY += (terminal - b.VY) * Math.Min(1.0, dt * 5.0);
                        b.VX *= (float)Math.Exp(-1.1 * dt);
                        b.VX += (float)(Math.Sin(Time * 2.1 + b.Id) * 16.0 * dt);
                        b.BodyLean = Clamp(b.VX / 260.0 + Math.Sin(Time * 1.9 + b.Id) * 0.08, -0.4, 0.4);
                    }
                    else
                    {
                        b.VY += Gravity * dt;
                        b.VX *= (float)Math.Exp(-0.18 * dt);
                        b.BodyLean = Clamp(b.VX / 400.0, -0.6, 0.6);
                    }
                    double ox = b.X;
                    b.X += b.VX * dt;
                    b.Y += b.VY * dt;
                    if (b.X < 16) { b.X = 16; b.VX = Math.Abs(b.VX) * 0.4; }
                    if (b.X > Width - 16) { b.X = Width - 16; b.VX = -Math.Abs(b.VX) * 0.4; }
                    if (TryAttachWall(b, false)) continue;
                    surf = GroundSurfaceY(b.X) + 0.5;
                    if (b.Y >= surf)
                    {
                        bool wasParachute = b.Parachute;
                        double impact = Math.Abs(b.VY);
                        b.Y = surf;
                        b.VY = 0; b.VX *= 0.25;
                        b.State = 0;
                        b.StateTimer = 0;
                        b.TargetX = b.X;
                        b.Parachute = false;
                        b.ParachuteOpen = 0;
                        b.LandingSquash = Math.Min(1.0, 0.35 + impact / 600.0);
                        SpawnSnowPuff(b.X, surf - 2, wasParachute ? 6 : 10, wasParachute ? 35 : 75);
                        if (impact > 320) { b.ReactionTimer = 0.55; b.ReactionKind = Rng.Next(6); }
                        b.ThrowCooldown = Math.Max(b.ThrowCooldown, 2.0);
                        if (Math.Abs(b.X - px) > 0) b.Facing = b.VX >= 0 ? 1 : -1;
                    }
                    continue;
                }

                if (b.State == 5)
                {
                    LedgeView lv = FindLedge(b.WallHwnd);
                    if (lv == null)
                    {
                        b.State = 4; b.Parachute = false; b.VX = b.WallSide * 18; b.VY = 0; continue;
                    }
                    double targetX = b.WallSide < 0 ? lv.Left - 11 * b.Scale : lv.Right + 11 * b.Scale;
                    b.X += (targetX - b.X) * Math.Min(1.0, dt * 20.0);
                    b.WallTargetY = lv.Top - 17 * b.Scale;
                    double climbSpeed = 50.0;
                    b.Y -= climbSpeed * dt;
                    b.WalkPhase += dt * 13.0;
                    b.ClimbPhase += dt * 5.4;
                    b.Facing = -b.WallSide;
                    b.BodyLean = 0;
                    if (b.Y <= b.WallTargetY)
                    {
                        b.Y = b.WallTargetY;
                        b.State = 6;
                        b.StateTimer = 2.2 + Rng.NextDouble() * 2.8;
                        b.ClimbDir = b.WallSide < 0 ? 1 : -1;
                        b.Facing = b.ClimbDir;
                        b.WallTopY = lv.Top;
                        SpawnSnowPuff(b.X, lv.Top, 4, 24);
                    }
                    continue;
                }

                if (b.State == 6)
                {
                    LedgeView lv = FindLedge(b.WallHwnd);
                    if (lv == null || lv.Right - lv.Left < 40)
                    {
                        b.State = 4; b.Parachute = false; b.VY = 0; continue;
                    }
                    b.StateTimer -= dt;
                    double step = b.ClimbDir * 20.0 * dt;
                    b.X += step;
                    double minX = lv.Left + 8, maxX = lv.Right - 8;
                    double vis = LedgeThickness(lv, b.X);
                    b.Y = lv.Top - Math.Min(30.0, vis) - 1.0;
                    b.WalkPhase += dt * 9.0;
                    b.Facing = b.ClimbDir;
                    bool leftEdge = b.StateTimer <= 0 ? (b.ClimbDir > 0 ? b.X > Width * 0.5 : b.X < Width * 0.5) : false;
                    if (b.X >= maxX + 4 || b.X <= minX - 4 || leftEdge)
                    {
                        // 从窗沿轻轻一跃，飘着降落伞回到雪地。
                        b.State = 4;
                        b.Parachute = true;
                        b.ParachuteOpen = 0;
                        b.VX = b.ClimbDir * 62;
                        b.VY = -95;
                        b.ClimbPhase = 0;
                        SpawnSnowPuff(b.X, lv.Top - 2, 5, 32);
                    }
                    continue;
                }

                if (b.State == 7)
                {
                    surf = GroundSurfaceY(b.X) + 0.5;
                    b.Y += (surf - b.Y) * Math.Min(1.0, dt * 16.0);
                    double dx = b.LadderX - b.X;
                    int dir = dx >= 0 ? 1 : -1;
                    b.Facing = dir;
                    b.X += dir * 66 * dt;
                    b.WalkPhase += dt * 12;
                    b.LastStepX = RecordFootprint(b, b.X);
                    if (Math.Abs(b.LadderX - b.X) <= 6)
                    {
                        b.X = b.LadderX;
                        b.State = 8;
                        b.Facing = (int)-b.LadderSide;
                    }
                    continue;
                }

                if (b.State == 8)
                {
                    double tx = b.LadderX - b.LadderSide * 3.0;
                    b.X += (tx - b.X) * Math.Min(1.0, dt * 10.0);
                    b.Y -= 43.0 * dt;
                    b.WalkPhase += dt * 17;
                    b.Facing = (int)-b.LadderSide;
                    b.BodyLean = b.LadderSide * 0.1;
                    if (b.Y <= b.LadderTopY + 3)
                    {
                        b.Y = b.LadderTopY;
                        b.State = 9;
                        b.StateTimer = 1.5;
                        b.Hop = 1.0;
                        for (int t = 0; t < Trees.Count; t++)
                        {
                            ChristmasTree tree = Trees[t];
                            if (Math.Abs(tree.BaseX - LadderTreeBaseX(b)) < tree.Height * 0.75)
                            {
                                tree.Shake = 1.0;
                                tree.TargetGrowth = Math.Min(1.0, tree.Growth + 0.012);
                                // 帮树挂上一点新雪光。
                                SpawnSparkles(tree.BaseX + b.LadderSide * tree.Height * tree.Growth * 0.22, b.Y - 6, 20, 3);
                                break;
                            }
                        }
                        SpawnSparkles(b.X, b.Y - 8, 18, 3);
                    }
                    continue;
                }

                if (b.State == 9)
                {
                    b.StateTimer -= dt;
                    b.Y += Math.Sin(Time * 11 + b.Id) * 5 * dt;
                    b.Facing = (int)-b.LadderSide;
                    if (b.StateTimer <= 0)
                    {
                        b.State = 4;
                        b.Parachute = true;
                        b.ParachuteOpen = 0.25;
                        b.VX = -b.LadderSide * 72;
                        b.VY = -95;
                    }
                    continue;
                }

                // ---------- 地面状态：张望 / 悠闲散步
                surf = GroundSurfaceY(b.X) + 0.5;
                b.Y += (surf - b.Y) * Math.Min(1.0, dt * 14.0);
                if (b.ReactionTimer > 0)
                {
                    // 被点了一下：原地旋转、蹦跳或朝鼠标丢一颗小雪球。
                    b.Facing = MouseX >= b.X ? 1 : -1;
                    b.WalkPhase += dt * 14;
                    if (b.Hop <= 0 && b.ReactionTimer < 0.7 && b.ReactionTimer > 0.55) b.Hop = 0.8;
                    continue;
                }
                if (b.State == 1)
                {
                    b.StateTimer -= dt;
                    b.WalkPhase += dt * 2.0;
                    if (b.StateTimer <= 0)
                    {
                        // 选一个新的散步目的地，尽量往屏幕中间靠，别走出屏幕。
                        b.TargetX = 38 + Rng.NextDouble() * Math.Max(20, Width - 76);
                        if (Math.Abs(b.TargetX - b.X) < 70)
                            b.TargetX = Clamp(b.X + (b.X < Width * 0.5 ? 1 : -1) * (90 + Rng.NextDouble() * 180), 32, Width - 32);
                        b.State = 0;
                        b.StateTimer = 0;
                    }
                }
                else
                {
                    double dx = b.TargetX - b.X;
                    if (Math.Abs(dx) < 5 || b.StateTimer < -14)
                    {
                        b.State = 1;
                        b.StateTimer = 1.4 + Rng.NextDouble() * 3.3;
                    }
                    else
                    {
                        int dir = dx > 0 ? 1 : -1;
                        b.Facing = dir;
                        double speed = 9.0 + (b.Kind == 0 ? 4.0 : (b.Kind == 1 ? 2.5 : (b.Kind == 2 ? 0.5 : 0.0)));
                        b.X += dir * speed * dt;
                        b.WalkPhase += dt * (3.0 + speed * 0.62);
                        b.LastStepX = RecordFootprint(b, b.X);
                    }
                }
                b.X = Math.Max(22, Math.Min(Width - 22, b.X));
                if (b.ThrowCooldown <= 0 && b.State <= 1 && !b.Dragged)
                {
                    if (Rng.NextDouble() < 0.16)
                    {
                        SpawnToyCannon(b);
                        b.ThrowCooldown = 19.0 + Rng.NextDouble() * 15.0;
                    }
                    else
                    {
                        BuddyThrow(b);
                        b.ThrowCooldown = 6.5 + Rng.NextDouble() * 10.0;
                    }
                }
            }
        }

        private double RecordFootprint(SnowBuddy b, double x)
        {
            if (Settings.FootprintsEnabled && Math.Abs(x - b.LastStepX) > 9.5)
            {
                Footprint f = new Footprint();
                f.X = x;
                f.Y = GroundSurfaceY(x) + 1.2;
                f.Born = Time;
                f.Rot = Rng.NextDouble() * 0.35 - 0.175;
                f.Side = ((int)(Math.Abs(x) / 9.5)) & 1;
                Footprints.Add(f);
                if (Footprints.Count > 220) Footprints.RemoveAt(0);
                return x;
            }
            return b.LastStepX;
        }

        private double LadderTreeBaseX(SnowBuddy b)
        {
            // LadderX 相对树干的偏移量不超过树高的一半，找最近的树即可。
            double best = 0, bd = 1e12;
            for (int i = 0; i < Trees.Count; i++)
            {
                double d = Math.Abs(Trees[i].BaseX - b.LadderX);
                if (d < bd) { bd = d; best = Trees[i].BaseX; }
            }
            return best;
        }

        private void BuddyThrow(SnowBuddy b)
        {
            if (Shots.Count > 40) return;
            if (Rng.NextDouble() < 0.6) b.Facing = b.X < Width * 0.5 ? 1 : -1;
            SnowballShot s = new SnowballShot();
            s.X = b.X + b.Facing * 15 * b.Scale;
            s.Y = b.Y - 31 * b.Scale;
            s.VX = b.Facing * (130 + Rng.NextDouble() * 160);
            s.VY = -(290 + Rng.NextDouble() * 125);
            s.R = 4.2;
            s.Kind = 0;
            s.Seed = Rng.NextDouble() * 6.28;
            Shots.Add(s);
            b.ThrowTimer = 0.48;
            b.BodyLean = b.Facing * 0.25;
            b.SnowBallsThrown++;
            SnowballsThrown++;
            SpawnSnowPuff(s.X, s.Y, 2, 18);
        }

        private void SpawnToyCannon(SnowBuddy b)
        {
            if (!Settings.BuddiesEnabled) return;
            if (Cannons.Count >= 4) Cannons.RemoveAt(0);
            ToyCannon c = new ToyCannon();
            c.X = b.X + b.Facing * 24 * b.Scale;
            c.Y = GroundSurfaceY(c.X);
            c.Facing = b.Facing;
            c.Angle = -0.9 - Rng.NextDouble() * 0.3;
            c.ShotsLeft = 4;
            c.Cooldown = 0.45;
            c.Life = 6.5;
            c.Style = b.Kind % 4;
            c.OwnerId = b.Id;
            c.Scale = 0.9 + Rng.NextDouble() * 0.2;
            Cannons.Add(c);
            b.ThrowTimer = 0.6;
            b.BodyLean = b.Facing * 0.15;
            b.Hop = 0.6;
            ShowToast("小伙伴搬来了一门雪球炮！", "软绵绵的雪弹，只会炸出一朵雪花。", 0);
        }

        private void UpdateCannons(double dt)
        {
            for (int i = Cannons.Count - 1; i >= 0; i--)
            {
                ToyCannon c = Cannons[i];
                c.Life -= dt;
                c.Recoil *= (float)Math.Exp(-8 * dt);
                c.WheelAngle += dt * 0.2;
                c.Y += (GroundSurfaceY(c.X) - c.Y) * Math.Min(1.0, dt * 12);
                c.Cooldown -= dt;
                if (c.ShotsLeft > 0 && c.Cooldown <= 0)
                {
                    double muzzle = 26 * c.Scale;
                    SnowballShot s = new SnowballShot();
                    s.X = c.X + c.Facing * (Math.Cos(c.Angle) * muzzle) + c.Facing * 6;
                    s.Y = c.Y - 17 * c.Scale + Math.Sin(c.Angle) * muzzle;
                    double speed = 460 + Rng.NextDouble() * 170;
                    s.VX = c.Facing * Math.Cos(c.Angle) * speed;
                    s.VY = Math.Sin(c.Angle) * speed;
                    s.R = 5.6 + Rng.NextDouble() * 1.8;
                    s.Kind = 1;
                    s.Seed = Rng.NextDouble() * 6.28;
                    Shots.Add(s);
                    c.ShotsLeft--;
                    c.Cooldown = 0.62;
                    c.Recoil = 1.0;
                    SnowballsThrown++;
                    for (int k = 0; k < 5; k++)
                    {
                        double a = c.Angle + (Rng.NextDouble() - 0.5) * 0.8;
                        AddParticle(4, s.X, s.Y, c.Facing * Math.Cos(a) * (35 + Rng.NextDouble() * 55), Math.Sin(a) * (35 + Rng.NextDouble() * 55),
                            0.55 + Rng.NextDouble() * 0.35, 4 + Rng.NextDouble() * 5, Rng.Next(4), -22, 1.8, 1);
                    }
                    SpawnSparkles(s.X, s.Y, 5, 2);
                    if (c.ShotsLeft <= 0)
                    {
                        // 打完最后一颗，过一小会儿再收走小炮，给小朋友留足观赏时间。
                        c.Life = Math.Min(c.Life, 2.2);
                    }
                }
                if (c.Life <= 0) Cannons.RemoveAt(i);
            }
        }

        private void UpdateShots(double dt)
        {
            for (int i = Shots.Count - 1; i >= 0; i--)
            {
                SnowballShot s = Shots[i];
                s.Age += dt;
                s.VY += 560.0 * dt;
                s.X += s.VX * dt;
                s.Y += s.VY * dt;
                s.Spin += dt * (4.0 + Math.Abs(s.VX) * 0.01);
                s.TrailTimer -= dt;
                if (s.TrailTimer <= 0 && s.Kind != 0)
                {
                    s.TrailTimer = 0.045;
                    AddParticle(0, s.X + (Rng.NextDouble() - 0.5) * s.R, s.Y, -s.VX * 0.04 + (Rng.NextDouble() - 0.5) * 12, 4,
                        0.3 + Rng.NextDouble() * 0.25, 1.2 + Rng.NextDouble() * 1.4, 0, 16, 0.6, 1);
                }
                double surf = GroundSurfaceY(s.X);
                bool hit = s.Y + s.R >= surf && s.VY > 0;
                // 雪弹落在伙伴附近会逗得伙伴跳一下。
                if (!hit && s.Age > 0.1)
                {
                    for (int b = 0; b < Buddies.Count; b++)
                    {
                        SnowBuddy buddy = Buddies[b];
                        if (buddy.Dragged || buddy.State == 4) continue;
                        if (Math.Abs(s.X - buddy.X) < 17 && s.Y > buddy.Y - 34 && s.Y < buddy.Y + 4)
                        {
                            buddy.ReactionTimer = 0.8;
                            buddy.ReactionKind = Rng.Next(6);
                            buddy.Hop = 1.0;
                            hit = true;
                            break;
                        }
                    }
                }
                if (hit)
                {
                    if (hit) SpawnSnowPuff(s.X, Math.Min(surf, s.Y + s.R), s.Kind == 0 ? 5 : 8, s.Kind == 0 ? 42 : 72);
                    Shots.RemoveAt(i);
                }
                else if (s.X < -80 || s.X > Width + 80 || s.Y > Height + 80 || s.Age > 8)
                {
                    Shots.RemoveAt(i);
                }
            }
        }

        private void ReleaseBuddy(double mx, double my)
        {
            SnowBuddy b = grabbedBuddy;
            grabbedBuddy = null;
            if (b == null) return;
            b.Dragged = false;
            b.State = 4;
            b.Parachute = false;
            b.ParachuteOpen = 0;
            double speed = Math.Sqrt(MouseVX * MouseVX + MouseVY * MouseVY);
            if (speed > 150)
            {
                b.VX = Clamp(MouseVX * 1.05, -1600, 1600);
                b.VY = Clamp(MouseVY * 1.05, -1500, 1200);
            }
            else { b.VX = 0; b.VY = 0; }
            if (b.VY < -120 || speed > 460) b.Parachute = true;
            b.BodyLean = 0;
            if (TryAttachWall(b, true)) return;
            if (b.VY >= 0 && speed < 150)
            {
                // 只是轻轻放下：让它落到最近的地面或雪堆上。
                b.Parachute = false;
            }
        }

        private bool TryAttachWall(SnowBuddy b, bool fromDrag)
        {
            if (Engine == null || Engine.Ledges == null) return false;
            for (int i = 0; i < Engine.Ledges.Count; i++)
            {
                LedgeView lv = Engine.Ledges[i];
                if (lv == null) continue;
                double w = lv.Right - lv.Left;
                if (w < 74 || w > Width * 1.05) continue;
                if (lv.Top < 24 || lv.Top > Height - 70) continue;
                if (b.Y < lv.Top - 34 || b.Y > lv.Top + 620) continue;
                int side = 0;
                if (fromDrag)
                {
                    if (Math.Abs(b.X - lv.Left) <= 24) side = -1;
                    else if (Math.Abs(b.X - lv.Right) <= 24) side = 1;
                }
                else
                {
                    // 飞行中擦到窗口侧沿：吸附到外侧，像小壁虎一样往上爬。
                    if (b.VX < -35 && b.X >= lv.Left - 3 && b.X <= lv.Left + 32) side = -1;
                    else if (b.VX < -85 && b.X >= lv.Left && b.X <= lv.Left + 48 && b.Y < lv.Top + 200) side = -1;
                    else if (b.VX > 35 && b.X <= lv.Right + 3 && b.X >= lv.Right - 32) side = 1;
                    else if (b.VX > 85 && b.X <= lv.Right && b.X >= lv.Right - 48 && b.Y < lv.Top + 200) side = 1;
                }
                if (side == 0) continue;
                b.State = 5;
                b.WallHwnd = lv.Hwnd;
                b.WallSide = side;
                b.WallTargetY = lv.Top - 17 * b.Scale;
                b.WallTopY = lv.Top;
                b.VX = 0; b.VY = 0;
                b.Parachute = false;
                b.ParachuteOpen = 0;
                b.Y = Math.Max(b.Y, lv.Top + 26);
                b.ReactionTimer = 0;
                SpawnSnowPuff(b.X, b.Y + 8, 4, 24);
                return true;
            }
            return false;
        }

        private LedgeView FindLedge(IntPtr hwnd)
        {
            if (Engine == null || Engine.Ledges == null) return null;
            for (int i = 0; i < Engine.Ledges.Count; i++)
            {
                LedgeView lv = Engine.Ledges[i];
                if (lv != null && lv.Hwnd == hwnd && lv.Right - lv.Left > 30) return lv;
            }
            return null;
        }

        private double LedgeThickness(LedgeView lv, double x)
        {
            if (lv == null || lv.Vis == null || lv.Vis.Length == 0) return 0;
            int idx = (int)Math.Floor((x - lv.Left) / SnowEngine.SPACING);
            if (idx < 0) idx = 0;
            if (idx >= lv.Vis.Length) idx = lv.Vis.Length - 1;
            double v = lv.Vis[idx];
            if (double.IsNaN(v) || v < 0) return 0;
            return v;
        }

        private void TriggerLadderEvent()
        {
            if (Trees.Count == 0 || Buddies.Count == 0) return;
            // 找一位正在地面闲逛、最近没有特殊任务的伙伴。
            SnowBuddy chosen = null;
            for (int tries = 0; tries < 6; tries++)
            {
                SnowBuddy b = Buddies[Rng.Next(Buddies.Count)];
                if (b.State == 0 || b.State == 1) { chosen = b; break; }
            }
            if (chosen == null) return;
            ChristmasTree tree = Trees[Rng.Next(Trees.Count)];
            int side = tree.BaseX > Width * 0.5 ? -1 : 1;
            if (Rng.NextDouble() < 0.35) side = -side;
            // 别让云梯伸到屏幕外面去。
            double x = tree.BaseX + side * (tree.Height * tree.Growth * 0.23 + 18);
            if (x < 25 || x > Width - 25) { side = -side; x = tree.BaseX + side * (tree.Height * tree.Growth * 0.23 + 18); }
            x = Clamp(x, 25, Width - 25);
            chosen.LadderX = x;
            chosen.LadderSide = side;
            chosen.State = 7;
            chosen.ReactionTimer = 0;
            chosen.ThrowTimer = 0;
            chosen.Hop = 0.4;
            chosen.LadderTopY = tree.BaseY - tree.Height * tree.Growth * 0.62;
            if (chosen.LadderTopY < 60) chosen.LadderTopY = 60;
        }

        // ------------------------------------------------------------------ snowballs
        private void UpdateBalls(double dt)
        {
            if (grabbedBall != null && !Balls.Contains(grabbedBall)) { grabbedBall = null; }
            for (int i = Balls.Count - 1; i >= 0; i--)
            {
                SnowBall b = Balls[i];
                b.Life += dt;
                b.GrowFlash = Math.Max(0, b.GrowFlash - dt * 5);
                if (b.Held)
                {
                    if (grabbedBall != b) { b.Held = false; b.Grounded = false; continue; }
                    double surf = GroundSurfaceY(b.X);
                    if (b.Grounded)
                    {
                        // 手掌贴在雪地上滚动：鼠标横移，雪球在雪里越滚越大。
                        double tx = MouseX + b.DragOffsetX;
                        double oldX = b.X;
                        b.X += (tx - b.X) * Math.Min(1.0, dt * 20.0);
                        double moved = Math.Abs(b.X - oldX);
                        rollDistance += moved;
                        if (MouseY < surf - b.R - 24)
                        {
                            b.Grounded = false;
                        }
                        else
                        {
                            b.Y = GroundSurfaceY(b.X) - b.R;
                            if (moved > 0.01 && b.R < 44)
                            {
                                double before = b.R;
                                b.R = Math.Min(44.0, b.R + moved * 0.057 / Math.Sqrt(Math.Max(4.0, b.R)));
                                b.Angle += moved / Math.Max(4.0, b.R) * (b.X > oldX ? 1 : -1);
                                if (b.R - before > 0.035) b.GrowFlash = Math.Min(1.0, b.GrowFlash + 0.25);
                            }
                            if (rollDistance > 14 && Rng.NextDouble() < dt * 24 && b.R > 8)
                            {
                                SpawnSnowPuff(b.X - Math.Sign(moved) * b.R * 0.5, b.Y + b.R * 0.75, 1, 16);
                                rollDistance = 0;
                            }
                        }
                    }
                    if (!b.Grounded)
                    {
                        // 举在手里准备扔出去；雪球跟着鼠标，有一点柔软的滞后。
                        b.X += (MouseX - b.X) * Math.Min(1.0, dt * 30.0);
                        b.Y += (MouseY - b.Y) * Math.Min(1.0, dt * 30.0);
                        b.DragOffsetY = 0;
                    }
                    continue;
                }

                // ---------- 自由运动：抛物线、落地反弹与碎裂
                double surface = GroundSurfaceY(b.X);
                b.VY += Gravity * dt;
                b.Angle += b.VX / Math.Max(4.0, b.R) * dt;
                double oldY = b.Y;
                b.X += b.VX * dt;
                b.Y += b.VY * dt;
                if (b.X < b.R + 2) { b.X = b.R + 2; b.VX = Math.Abs(b.VX) * 0.42; }
                if (b.X > Width - b.R - 2) { b.X = Width - b.R - 2; b.VX = -Math.Abs(b.VX) * 0.42; }
                // 从高处落到屏幕外？删除，避免看不见的球占着资源。
                if (b.Y - b.R > Height + 160 || b.X < -200 || b.X > Width + 200) { Balls.RemoveAt(i); continue; }
                double hitY = GroundSurfaceY(b.X) - b.R;
                if (b.Y >= hitY && b.VY > 0)
                {
                    double impact = b.VY;
                    double totalSpeed = Math.Sqrt(b.VX * b.VX + b.VY * b.VY);
                    if ((impact > 640 || totalSpeed > 980) && b.R > 9)
                    {
                        // 重摔：雪球碎成一团蓬松的雪雾与冰晶。
                        SpawnSnowBurst(b.X, hitY + b.R, Math.Min(26, 10 + (int)(b.R * 0.3)), Math.Min(240, 50 + impact * 0.22), 5);
                        SpawnSnowPuff(b.X, hitY + b.R, 8, 70);
                        Balls.RemoveAt(i);
                        continue;
                    }
                    b.Y = hitY;
                    b.VY = -impact * 0.31;
                    b.VX *= 0.84;
                    SpawnSnowPuff(b.X, hitY + b.R, Math.Min(6, 1 + (int)(impact / 180)), Math.Min(75, 18 + impact * 0.09));
                    if (Math.Abs(b.VY) < 42 && Math.Abs(b.VX) < 28)
                    {
                        b.VY = 0;
                        b.VX = 0;
                        b.Grounded = true;
                    }
                }
                if (b.Grounded || (Math.Abs(b.VY) < 1 && b.Y + b.R >= hitY - 3))
                {
                    b.Grounded = true;
                    b.VY = 0;
                    b.X += b.VX * dt;
                    // 在雪地上滚动的摩擦。
                    b.VX *= (float)Math.Exp(-1.08 * dt);
                    b.Angle += b.VX / Math.Max(4.0, b.R) * dt;
                    b.Y = GroundSurfaceY(b.X) - b.R;
                    // 滚动中也慢慢粘起细雪，越滚越圆。
                    if (Math.Abs(b.VX) > 18 && b.R < 44)
                        b.R = Math.Min(44.0, b.R + Math.Abs(b.VX) * dt * 0.011 / Math.Sqrt(Math.Max(4.0, b.R)));
                    if (Math.Abs(b.VX) < 2.2)
                    {
                        b.VX = 0;
                    }
                    if (b.X < b.R + 2) { b.X = b.R + 2; b.VX = Math.Abs(b.VX) * 0.4; }
                    if (b.X > Width - b.R - 2) { b.X = Width - b.R - 2; b.VX = -Math.Abs(b.VX) * 0.4; }
                }
            }
            TryCombineBalls();
        }

        private void ReleaseBall(double mx, double my)
        {
            SnowBall b = grabbedBall;
            grabbedBall = null;
            if (b == null) return;
            b.Held = false;
            double speed = Math.Sqrt(MouseVX * MouseVX + MouseVY * MouseVY);
            if (b.Grounded && speed < 190 && MouseY > GroundSurfaceY(b.X) - b.R - 18)
            {
                // 只是松开手：雪球乖乖停在雪地上。
                b.VY = 0;
                b.VX = Clamp(MouseVX * 0.18, -100, 100);
                b.Y = GroundSurfaceY(b.X) - b.R;
                return;
            }
            // 松开时带着鼠标的速度飞出去；向上、向下的甩动都会保留。
            b.Grounded = false;
            b.VX = Clamp(MouseVX * 1.05, -2200, 2200);
            b.VY = Clamp(MouseVY * 1.05, -2300, 2300);
            if (speed < 40) { b.VX = 0; b.VY = 0; }
            b.DragOffsetY = 0;
        }

        private void TryCombineBalls()
        {
            if (Balls.Count < 3) return;
            for (int i = 0; i < Balls.Count; i++)
            {
                SnowBall a = Balls[i];
                if (a.Held || a.R < 11 || a.Life < 0.35) continue;
                for (int j = i + 1; j < Balls.Count; j++)
                {
                    SnowBall b = Balls[j];
                    if (b.Held || b.R < 11 || b.Life < 0.35) continue;
                    if (Dist(a.X, a.Y, b.X, b.Y) > 190) continue;
                    for (int k = j + 1; k < Balls.Count; k++)
                    {
                        SnowBall c = Balls[k];
                        if (c.Held || c.R < 11 || c.Life < 0.35) continue;
                        if (Dist(a.X, a.Y, c.X, c.Y) > 190 || Dist(b.X, b.Y, c.X, c.Y) > 190) continue;
                        double cx = (a.X + b.X + c.X) / 3.0;
                        double cy = (a.Y + b.Y + c.Y) / 3.0;
                        double avgR = (a.R + b.R + c.R) / 3.0;
                        SnowBall[] parts = { a, b, c };
                        for (int p = 0; p < parts.Length; p++)
                        {
                            SpawnSnowPuff(parts[p].X, parts[p].Y + parts[p].R * 0.4, 5, 44);
                            SpawnSparkles(parts[p].X, parts[p].Y - 3, 4, 3);
                            Balls.Remove(parts[p]);
                        }
                        SnowMan s = new SnowMan();
                        s.X = cx;
                        s.BaseY = GroundSurfaceY(cx);
                        s.Size = Clamp(avgR * 1.18, 16.5, 49);
                        s.Phase = Rng.NextDouble() * 6.28;
                        s.Born = Time;
                        s.ScarfIndex = Rng.Next(4);
                        s.TipHat = Rng.NextDouble() > 0.3;
                        s.Wobble = 0.5;
                        s.Fade = 1.0;
                        s.Hop = 0.3;
                        if (Snowmen.Count >= 5) Snowmen.RemoveAt(0);
                        Snowmen.Add(s);
                        SnowmenBuilt++;
                        SpawnSparkles(cx, s.BaseY - s.Size * 2.3, 26, 3);
                        for (int p = 0; p < 18; p++)
                        {
                            AddParticle(2, cx + (Rng.NextDouble() - 0.5) * 22, s.BaseY - s.Size * 2.0 - Rng.NextDouble() * 24,
                                (Rng.NextDouble() - 0.5) * 150, -80 - Rng.NextDouble() * 140, 1.4 + Rng.NextDouble() * 1.1,
                                2.2 + Rng.NextDouble() * 2.4, Rng.Next(7), 175, 2.1, 2);
                        }
                        SpawnSnowBurst(cx, s.BaseY - s.Size, 14, 80, 1);
                        ShowToast("三个雪球合体——雪人诞生啦！⛄", "给它点一下，它会开心地晃晃脑袋。", 1);
                        if (Settings.Jingle) FestiveChimes.PlaySparkle();
                        if (Settings.FireworksEnabled) SpawnFirework(Clamp(cx, Width * 0.22, Width * 0.78), s.BaseY - 160, Rng.Next(3));
                        return;
                    }
                }
            }
        }

        private void UpdateSnowmen(double dt)
        {
            for (int i = Snowmen.Count - 1; i >= 0; i--)
            {
                SnowMan s = Snowmen[i];
                s.Wobble *= (float)Math.Exp(-2.6 * dt);
                s.Hop = Math.Max(0, s.Hop - dt * 3.2);
                s.BaseY += (GroundSurfaceY(s.X) - s.BaseY) * Math.Min(1.0, dt * 1.2);
                if (s.Dying)
                {
                    s.DieAge += dt;
                    s.Fade = Math.Max(0, 1 - s.DieAge / 1.0);
                    if (s.DieAge >= 1.0) Snowmen.RemoveAt(i);
                }
            }
        }

        // ------------------------------------------------------------------ dropped gifts / sleigh
        private void UpdateSleigh(double dt)
        {
            if (Sleigh.Active && !Settings.ReindeerEnabled) Sleigh.Active = false;
            if (Sleigh.Active)
            {
                Sleigh.Age += dt;
                double progress = Sleigh.Age / Sleigh.Duration;
                if (Settings.Jingle)
                {
                    nextSleighJingle -= dt;
                    if (nextSleighJingle <= 0)
                    {
                        FestiveChimes.PlayJingle();
                        nextSleighJingle = 2.6;
                    }
                }
                double[] moments = { 0.24, 0.39, 0.53, 0.67, 0.79 };
                while (Sleigh.Dropped < moments.Length && progress >= moments[Sleigh.Dropped])
                {
                    DropSleighGift();
                    Sleigh.Dropped++;
                }
                if (progress >= 1.0)
                {
                    Sleigh.Active = false;
                    nextReindeerTime = Settings.ReindeerInterval;
                }
            }
        }

        public double SleighX()
        {
            double p = Sleigh.Duration > 0 ? Sleigh.Age / Sleigh.Duration : 1;
            if (Sleigh.Direction >= 0) return -Width * 0.13 + p * Width * 1.27 + Sleigh.StartOffset;
            return Width * 1.13 - p * Width * 1.27 + Sleigh.StartOffset;
        }

        public double SleighY()
        {
            double p = Sleigh.Duration > 0 ? Sleigh.Age / Sleigh.Duration : 1;
            return Height * 0.145 + Math.Sin(p * Math.PI * 6.0 + 0.5) * 18.0 + Math.Sin(p * Math.PI * 2.0) * 28.0 + Sleigh.StartOffset * 0.9;
        }

        public bool StartReindeer()
        {
            if (Sleigh.Active || !Settings.Enabled || !Settings.ReindeerEnabled) return false;
            Sleigh.Active = true;
            Sleigh.Age = 0;
            Sleigh.Dropped = 0;
            Sleigh.Duration = 9.8;
            Sleigh.Direction = Rng.NextDouble() < 0.8 ? 1 : -1;
            Sleigh.StartOffset = (Rng.NextDouble() - 0.5) * Math.Min(70, Height * 0.06);
            nextSleighJingle = 0;
            ShowToast("叮叮当～圣诞老人的雪橇来啦！", "他往雪地里丢下了几份小礼物，记得去拆开。", 3);
            return true;
        }

        private void DropSleighGift()
        {
            if (!Settings.GiftsEnabled) return;
            if (DroppedGifts.Count >= 24) DroppedGifts.RemoveAt(0);
            DroppedGift g = new DroppedGift();
            g.X = Clamp(SleighX() - Sleigh.Direction * 72, 40, Width - 40);
            g.Y = SleighY() + 46;
            g.VX = -Sleigh.Direction * (22 + Rng.NextDouble() * 26);
            g.VY = 12 + Rng.NextDouble() * 18;
            g.Rot = (Rng.NextDouble() - 0.5) * 0.5;
            g.RotV = (Rng.NextDouble() - 0.5) * 1.6;
            g.ColorIndex = Rng.Next(7);
            g.Scale = 0.9 + Rng.NextDouble() * 0.24;
            g.RestY = GroundSurfaceY(g.X) - 10 * g.Scale;
            g.Age = 0;
            DroppedGifts.Add(g);
        }

        private void UpdateDroppedGifts(double dt)
        {
            for (int i = DroppedGifts.Count - 1; i >= 0; i--)
            {
                DroppedGift g = DroppedGifts[i];
                g.Age += dt;
                if (g.Opened)
                {
                    g.OpenAge += dt;
                    if (g.OpenAge > 1.0) DroppedGifts.RemoveAt(i);
                    continue;
                }
                if (!g.Rest)
                {
                    // 礼物盒系着小雪花降落伞，慢慢飘到雪地上。
                    g.VY = Math.Min(120.0, g.VY + 250.0 * dt);
                    g.VX *= (float)Math.Exp(-0.9 * dt);
                    g.VX += (float)(Math.Sin(Time * 2.4 + g.X * 0.02) * 20.0 * dt);
                    g.X += g.VX * dt;
                    g.Y += g.VY * dt;
                    g.Rot += g.RotV * dt;
                    g.Rot *= (float)Math.Exp(-0.75 * dt);
                    double surf = GroundSurfaceY(g.X) - 10 * g.Scale;
                    if (g.Y >= surf)
                    {
                        g.Y = surf;
                        g.RestY = surf;
                        g.Rest = true;
                        g.VX = 0; g.VY = 0;
                        SpawnSnowPuff(g.X, g.Y + 8, 5, 30);
                        SpawnSparkles(g.X, g.Y - 8, 5, 3);
                    }
                    if (g.Y > Height + 60 || g.Age > 30) DroppedGifts.RemoveAt(i);
                }
                else
                {
                    // 落在雪地上的礼物可以停留 45 秒左右，等主人来拆。
                    g.Y += (GroundSurfaceY(g.X) - 10 * g.Scale - g.Y) * Math.Min(1.0, dt * 1.2);
                    if (g.Age > 55) DroppedGifts.RemoveAt(i);
                }
            }
        }

        // ------------------------------------------------------------------ bursts / particles
        private void SpawnGiftBurst(double x, double y, int colorIndex)
        {
            SpawnSparkles(x, y, 22, 3);
            for (int i = 0; i < 24; i++)
            {
                double a = Rng.NextDouble() * Math.PI * 2;
                double sp = 45 + Rng.NextDouble() * 150;
                AddParticle(2, x, y, Math.Cos(a) * sp, Math.Sin(a) * sp - 40, 1.1 + Rng.NextDouble() * 1.1,
                    2.2 + Rng.NextDouble() * 2.8, (colorIndex + Rng.Next(4)) % 7, 170, 2.0, 2);
            }
            for (int i = 0; i < 8; i++)
            {
                double a = Rng.NextDouble() * Math.PI * 2;
                AddParticle(1, x, y, Math.Cos(a) * (25 + Rng.NextDouble() * 65), Math.Sin(a) * (25 + Rng.NextDouble() * 65) - 20,
                    0.6 + Rng.NextDouble() * 0.7, 5 + Rng.NextDouble() * 6, 3, -28, 2.4, 1.0);
            }
            AddParticle(3, x, y - 4, 8, -38, 1.5, 15, 2, -25, 0.7, 2);
        }

        public void SpawnSparkles(double x, double y, int count, int starKind)
        {
            if (Particles.Count > 680) return;
            for (int i = 0; i < count; i++)
            {
                double a = Rng.NextDouble() * Math.PI * 2;
                double sp = 12 + Rng.NextDouble() * 64;
                AddParticle(1, x + (Rng.NextDouble() - 0.5) * 12, y + (Rng.NextDouble() - 0.5) * 12,
                    Math.Cos(a) * sp, Math.Sin(a) * sp - 14, 0.5 + Rng.NextDouble() * 0.85,
                    3.5 + Rng.NextDouble() * 6.5, starKind >= 0 ? starKind : Rng.Next(7), -20, 2.0, 1.0);
            }
        }

        public void SpawnSnowPuff(double x, double y, int count, double power)
        {
            if (Particles.Count > 680) return;
            for (int i = 0; i < count; i++)
            {
                double a = -Math.PI * 0.5 + (Rng.NextDouble() - 0.5) * 2.3;
                double sp = power * (0.25 + Rng.NextDouble() * 0.75);
                AddParticle(0, x + (Rng.NextDouble() - 0.5) * 8, y - Rng.NextDouble() * 3,
                    Math.Cos(a) * sp, Math.Sin(a) * sp, 0.55 + Rng.NextDouble() * 0.9,
                    2.2 + Rng.NextDouble() * 4.5, 0, 120, 1.6, 1.0);
            }
        }

        public void SpawnSnowBurst(double x, double y, int count, double power, int kind)
        {
            if (Particles.Count > 680) return;
            for (int i = 0; i < count; i++)
            {
                double a = -Math.PI * 0.5 + (Rng.NextDouble() - 0.5) * 3.6;
                double sp = power * (0.18 + Rng.NextDouble() * 0.82);
                AddParticle(kind == 5 ? (Rng.NextDouble() < 0.45 ? 1 : 0) : (Rng.NextDouble() < 0.25 ? 1 : 0),
                    x + (Rng.NextDouble() - 0.5) * 10, y + (Rng.NextDouble() - 0.5) * 10,
                    Math.Cos(a) * sp, Math.Sin(a) * sp - 15, 0.55 + Rng.NextDouble() * 1.15,
                    2.6 + Rng.NextDouble() * 5.5, Rng.Next(3), kind == 5 ? 260 : 120, 1.1, 1.0);
            }
        }

        public void AddParticle(int kind, double x, double y, double vx, double vy, double life, double size, int colorIndex,
            double gravity, double drag, double terminal)
        {
            if (Particles.Count >= 720) return;
            FxParticle p = new FxParticle();
            p.Kind = kind;
            p.X = x; p.Y = y; p.VX = vx; p.VY = vy;
            p.Life = life; p.MaxLife = life;
            p.Size = size;
            p.ColorIndex = colorIndex;
            p.Gravity = gravity;
            p.Drag = drag;
            p.Rot = Rng.NextDouble() * 6.28;
            p.RotV = (Rng.NextDouble() - 0.5) * 7.0;
            p.AgeMeaningful = terminal;
            p.TrailSeed = Rng.NextDouble() * 100;
            Particles.Add(p);
        }

        private void UpdateParticles(double dt)
        {
            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                FxParticle p = Particles[i];
                p.Life -= dt;
                if (p.Life <= 0) { Particles.RemoveAt(i); continue; }
                p.VY += p.Gravity * dt;
                double damp = Math.Exp(-p.Drag * dt);
                p.VX *= damp;
                p.VY *= damp;
                p.X += p.VX * dt;
                p.Y += p.VY * dt;
                p.Rot += p.RotV * dt;
                if (p.Kind == 2 || p.Kind == 1)
                {
                    if (p.X < -30) p.X = Width + 20;
                    if (p.X > Width + 30) p.X = -20;
                }
            }
        }

        // ------------------------------------------------------------------ fireworks, meteors, toasts, plow
        private void UpdateAmbientEvents(double dt)
        {
            // 雪花形状的烟花。
            nextFireworkTime -= dt;
            if (Settings.FireworksEnabled && nextFireworkTime <= 0)
            {
                SpawnFirework(Width * (0.12 + Rng.NextDouble() * 0.76), Height * (0.10 + Rng.NextDouble() * 0.23), Rng.Next(4));
                nextFireworkTime = 15.0 + Rng.NextDouble() * 22.0;
            }
            for (int i = Fireworks.Count - 1; i >= 0; i--)
            {
                FireworkBurst f = Fireworks[i];
                if (f.Delay > 0) { f.Delay -= dt; continue; }
                f.Age += dt;
                if (f.Age >= f.Life) Fireworks.RemoveAt(i);
            }

            nextMeteorTime -= dt;
            if (Settings.MeteorsEnabled && nextMeteorTime <= 0)
            {
                WishingStar s = new WishingStar();
                s.X = Width * (0.32 + Rng.NextDouble() * 0.72);
                s.Y = Height * (0.04 + Rng.NextDouble() * 0.22);
                double speed = 290 + Rng.NextDouble() * 160;
                s.VX = -speed * 0.78;
                s.VY = speed * 0.46;
                s.Life = 1.5 + Rng.NextDouble() * 0.7;
                s.Size = 2.0 + Rng.NextDouble() * 1.4;
                s.Phase = Rng.NextDouble() * 6.28;
                Meteors.Add(s);
                nextMeteorTime = 9.0 + Rng.NextDouble() * 13.0;
            }
            for (int i = Meteors.Count - 1; i >= 0; i--)
            {
                WishingStar s = Meteors[i];
                s.Age += dt;
                s.X += s.VX * dt;
                s.Y += s.VY * dt;
                if (s.Age >= s.Life || s.Y > Height * 0.55 || s.X < -50) Meteors.RemoveAt(i);
            }

            // 自动驯鹿雪橇。
            if (Settings.ReindeerEnabled && !Sleigh.Active)
            {
                nextReindeerTime -= dt;
                if (nextReindeerTime <= 0)
                {
                    StartReindeer();
                    nextReindeerTime = Math.Max(30.0, Settings.ReindeerInterval);
                }
            }

            // 自动雪球大炮：没有伙伴的时候偶尔也会在雪地边冒出一门小炮。
            if (Settings.SnowballsEnabled) nextAutoCannonTime -= dt;
            if (Settings.SnowballsEnabled && nextAutoCannonTime <= 0)
            {
                nextAutoCannonTime = 25.0 + Rng.NextDouble() * 25.0;
                if (Cannons.Count == 0 && Shots.Count == 0 && Rng.NextDouble() < 0.38)
                {
                    ToyCannon c = new ToyCannon();
                    c.X = Width * (0.15 + Rng.NextDouble() * 0.7);
                    c.Y = GroundSurfaceY(c.X);
                    c.Facing = c.X < Width * 0.5 ? 1 : -1;
                    c.Angle = -1.0 - Rng.NextDouble() * 0.22;
                    c.ShotsLeft = 3;
                    c.Cooldown = 0.6;
                    c.Life = 6.2;
                    c.Style = Rng.Next(4);
                    c.Scale = 1.0;
                    Cannons.Add(c);
                }
            }

            // 伙伴搭起圣诞蝴蝶结云梯，爬到树上挂礼物。
            nextLadderTime -= dt;
            if (Settings.BuddiesEnabled && Settings.TreesEnabled && nextLadderTime <= 0)
            {
                TriggerLadderEvent();
                nextLadderTime = 45.0 + Rng.NextDouble() * 40.0;
            }
        }

        public void SpawnFirework(double x, double y, int shape)
        {
            if (Fireworks.Count >= 7) Fireworks.RemoveAt(0);
            FireworkBurst f = new FireworkBurst();
            f.X = x; f.Y = y;
            f.Age = 0;
            f.Life = 1.7 + Rng.NextDouble() * 0.75;
            f.Radius = 55 + Rng.NextDouble() * 70;
            f.Hue = Rng.NextDouble() * 6.28;
            f.Seed = Rng.NextDouble() * 6.28;
            f.Shape = shape;
            f.ColorCount = 1 + Rng.Next(3);
            f.Delay = 0;
            Fireworks.Add(f);
        }

        public void ShowToast(string title, string sub, int icon)
        {
            ToastNote t = new ToastNote();
            t.Title = title;
            t.Sub = sub;
            t.Icon = icon;
            Toasts.Add(t);
            if (Toasts.Count > 3) Toasts.RemoveAt(0);
        }

        private void UpdateToasts(double dt)
        {
            for (int i = Toasts.Count - 1; i >= 0; i--)
            {
                Toasts[i].Age += dt;
                if (Toasts[i].Age > Toasts[i].Life) Toasts.RemoveAt(i);
            }
        }

        public bool StartPlow()
        {
            if (!Settings.Enabled || !Settings.PlowEnabled || Plow.Active) return false;
            BeginPlow();
            ShowToast("铲雪车嘟嘟出发啦！", "它经过的地方，路面会重新变得干净亮堂。", 0);
            return true;
        }

        private void BeginPlow()
        {
            Plow.Active = true;
            Plow.Dir = Rng.NextDouble() < 0.5 ? 1 : -1;
            Plow.StartX = -112;
            Plow.X = Plow.Dir > 0 ? -112 : Width + 112;
            Plow.Age = 0;
            Plow.Speed = (Width + 260.0) / 7.2 * Settings.PlowSpeed;
            Plow.DistanceTotal = Width + 270.0;
            Plow.Style = Settings.PlowStyle;
            Plow.WheelAngle = 0;
            Plow.Cleared = 0;
            Plow.Leaving = false;
            Plow.StartX = Plow.X;
        }

        private void UpdatePlow(double dt)
        {
            if (Plow.Active)
            {
                Plow.Age += dt;
                Plow.WheelAngle += Plow.Speed * dt / 15.0;
                Plow.Bob = Math.Sin(Plow.Age * 15.0) * 1.1;
                Plow.BladeTilt = Math.Sin(Plow.Age * 21.0) * 0.045;
                Plow.X += Plow.Dir * Plow.Speed * dt;
                double front = Plow.X + Plow.Dir * 46;
                // 热刀片经过的地方，旧版雪层的热融内核会把雪温柔地化开。
                if (Engine != null)
                {
                    double groundY = Height - 10;
                    if (front > -40 && front < Width + 40)
                    {
                        try
                        {
                            Engine.OnMouse(front, groundY);
                            Engine.OnMouse(front + Plow.Dir * 32, groundY);
                        }
                        catch (Exception) { }
                    }
                }
                // 把地面上的散雪球和刚落下的礼物一起收走，别让它们挡在车前。
                for (int i = Balls.Count - 1; i >= 0; i--)
                {
                    SnowBall b = Balls[i];
                    if (!b.Held && Math.Abs(b.X - front) < 38 && b.Y + b.R > GroundSurfaceY(b.X) - 30)
                    {
                        SpawnSnowPuff(b.X, b.Y + b.R * 0.5, 6, 50);
                        Balls.RemoveAt(i);
                        Plow.Cleared++;
                    }
                }
                for (int i = DroppedGifts.Count - 1; i >= 0; i--)
                {
                    DroppedGift g = DroppedGifts[i];
                    if (!g.Opened && Math.Abs(g.X - front) < 34 && g.Rest)
                    {
                        SpawnSnowPuff(g.X, g.Y + 4, 5, 38);
                        DroppedGifts.RemoveAt(i);
                    }
                }
                for (int i = Footprints.Count - 1; i >= 0; i--)
                    if (Math.Abs(Footprints[i].X - front) < 36) Footprints.RemoveAt(i);
                if (Plow.Dir > 0 ? Plow.X > Width + 150 : Plow.X < -150)
                {
                    Plow.Active = false;
                    PlowTrips++;
                    plowTimer = 0;
                }
            }
            if (!Plow.Active && Settings.PlowEnabled)
            {
                plowTimer += dt;
                bool dueByTime = Settings.PlowInterval > 0 && plowTimer >= Settings.PlowInterval;
                bool dueBySnow = Settings.PlowAutoOnFull && GroundFullness() >= 0.80;
                if (dueByTime || dueBySnow) BeginPlow();
            }
        }
        // ------------------------------------------------------------------ small helpers
        private static double Dist(double ax, double ay, double bx, double by)
        {
            double dx = ax - bx, dy = ay - by;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double Clamp(double v, double a, double b)
        {
            return v < a ? a : (v > b ? b : v);
        }
    }
}

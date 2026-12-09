using System;
using System.Collections.Generic;

namespace SnowEffect
{
    /// <summary>User-tunable snow parameters.</summary>
    public class SnowSettings
    {
        public int Size = 3;

        /// <summary>
        /// How much snow there is, as flakes per megapixel of surface. Snow falls over an
        /// area, so the real number of flakes follows the size of the screen: one number
        /// that fits a small laptop and a large monitor.
        /// </summary>
        public int Quantity = 300;

        public int Speed = 2;

        /// <summary>
        /// How deep the snow may pile up, in DIP. It limits the ridge on the window edges and
        /// the drift on the bottom of the screen.
        /// </summary>
        public int Accumulation = 16;

        /// <summary>How fast the snow piles up.</summary>
        public double AccumulationSpeed = 0.2;

        public SnowSettings Clone()
        {
            SnowSettings s = new SnowSettings();
            s.Size = Size;
            s.Quantity = Quantity;
            s.Speed = Speed;
            s.Accumulation = Accumulation;
            s.AccumulationSpeed = AccumulationSpeed;
            return s;
        }

        public static SnowSettings Default()
        {
            return new SnowSettings();
        }
    }

    /// <summary>
    /// One falling snowflake.
    ///
    /// Depth (0 = far away, 1 = close to the viewer) drives size, fall speed, wind response and
    /// brightness, which gives the field a readable depth instead of a flat sheet of dots.
    /// </summary>
    public class Flake
    {
        public double X, Y, R, VX, VY, WindX, WindY;

        /// <summary>0 = far, 1 = near.</summary>
        public double Depth;

        /// <summary>Horizontal flutter: phase, angular speed, amplitude and the applied offset.</summary>
        public double SwayPhase, SwaySpeed, SwayAmp, SwayOffset;

        /// <summary>Twinkle phase, used to make near flakes glint.</summary>
        public double Twinkle, TwinkleSpeed;
    }

    /// <summary>A small piece of snow that is falling apart.</summary>
    public class Particle
    {
        public double X, Y, VX, VY, R, Life;

        /// <summary>How fast the life drains (per frame).</summary>
        public double Decay = 0.05;
    }

    /// <summary>
    /// The snow that has piled up on the top edge of one window.
    ///
    /// Every overlay owns its own ledge state: a window that straddles two monitors with
    /// different DPI therefore accumulates independently on each side instead of sharing
    /// (and corrupting) one bucket array.
    /// </summary>
    public sealed class LedgeView
    {
        public IntPtr Hwnd;

        /// <summary>Ledge geometry in the DIP space of the owning overlay.</summary>
        public double Left, Right, Top;

        /// <summary>Snow thickness per bucket; bucket width is <see cref="SnowEngine.SPACING"/>.</summary>
        public double[] Heights = new double[0];

        /// <summary>Visible horizontal spans of the top edge (DIP), flat left/right pairs.</summary>
        public double[] SpanLeft = new double[0];
        public double[] SpanRight = new double[0];
        public int SpanCount;

        /// <summary>Snow that still has to be released as particles.</summary>
        public double PendingSpill;
        public double PendingSpillEdge;

        /// <summary>Direction the spilled snow flies off (-1 = left, +1 = right).</summary>
        public double PendingSpillDir;

        /// <summary>True when the ledge holds no snow at all.</summary>
        public bool IsEmpty
        {
            get
            {
                for (int i = 0; i < Heights.Length; i++)
                {
                    if (Heights[i] > 0.01) return false;
                }
                return true;
            }
        }

        /// <summary>True when x lies on a part of the top edge that is actually visible.</summary>
        public bool ContainsX(double x)
        {
            for (int i = 0; i < SpanCount; i++)
            {
                if (x >= SpanLeft[i] && x <= SpanRight[i]) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// The snow simulation: falling flakes, wind, landing particles, the ground pile and the
    /// snow that sits on window edges.
    /// </summary>
    public class SnowEngine
    {
        public const double SPACING = 5.0;
        public const int MaxFlakes = 1200;
        public const int MaxParticles = 400;

        /// <summary>
        /// Angle of repose: the largest height difference (DIP) tolerated between two
        /// neighbouring buckets. Snow that is steeper than this slumps sideways, which is what
        /// turns a row of needles into a believable drift.
        /// </summary>
        public const double LedgeSlope = 0.75;

        /// <summary>
        /// How deep the snow may pile up (DIP). Taken from the settings, so the depth of the
        /// ridge and of the ground drift follow the same slider.
        /// </summary>
        public double MaxDepth
        {
            get { return Math.Max(0.0, Settings.Accumulation); }
        }

        public double Width;
        public double Height;
        public SnowSettings Settings;
        public readonly List<Flake> Flakes = new List<Flake>();
        public readonly List<Particle> Particles = new List<Particle>();
        public readonly List<LedgeView> Ledges = new List<LedgeView>();
        public double[] SnowHeight;

        public double MouseX = -1000;
        public double MouseY = -1000;

        /// <summary>Seconds of simulated time.</summary>
        public double Time;

        private double windX;
        private double windY;
        private readonly Random rng;

        public SnowEngine(double width, double height, SnowSettings settings, int seed)
        {
            rng = new Random(seed);
            Width = width;
            Height = height;
            Settings = settings.Clone();
            SnowHeight = new double[(int)Math.Ceiling(width / SPACING) + 1];
            InitFlakes();
        }

        public void Resize(double width, double height)
        {
            Width = width;
            Height = height;
            SnowHeight = new double[(int)Math.Ceiling(width / SPACING) + 1];
        }

        public void ApplySettings(SnowSettings settings)
        {
            Settings = settings.Clone();

            // The flakes keep their place. Changing the size or the speed must not make the
            // whole field jump to new positions, which reads as a glitch rather than a setting.
            int target = TargetFlakeCount;
            while (Flakes.Count > target) Flakes.RemoveAt(Flakes.Count - 1);
            while (Flakes.Count < target) Flakes.Add(CreateFlake(false));
            for (int i = 0; i < Flakes.Count; i++)
            {
                Flake f = Flakes[i];
                f.R = (Settings.Size * 0.5 + Rand() * 2.0) * (0.55 + 0.6 * f.Depth);
            }
        }

        /// <summary>
        /// How many flakes the field holds. Snow falls over an area, so the number of flakes
        /// has to follow the size of the surface: with a fixed count a large monitor would
        /// look four times emptier than a small one with the same setting. The setting is
        /// read as flakes per megapixel, and the floor keeps a small surface from being
        /// empty.
        /// </summary>
        public int TargetFlakeCount
        {
            get
            {
                double area = Width * Height;
                int count = (int)Math.Round(Settings.Quantity * area / 1000000.0);
                if (count < 80) count = 80;
                if (count > MaxFlakes) count = MaxFlakes;
                return count;
            }
        }

        public void InitFlakes()
        {
            int count = TargetFlakeCount;
            Flakes.Clear();
            for (int i = 0; i < count; i++)
            {
                Flakes.Add(CreateFlake(false));
            }
        }

        private Flake CreateFlake(bool fromTop)
        {
            Flake f = new Flake();
            f.Depth = Math.Pow(Rand(), 0.75);
            f.X = Rand() * Width;
            f.Y = fromTop ? -10 : Rand() * Height;

            // Bigger flakes are closer to the camera: they look larger and fall faster.
            f.R = (Settings.Size * 0.5 + Rand() * 2.0) * (0.55 + 0.6 * f.Depth);
            f.VX = (Rand() - 0.5) * 0.3 * (0.4 + 0.8 * f.Depth);
            f.VY = (0.3 + Rand() * 0.5) * (0.6 + 0.7 * f.Depth);

            f.SwayPhase = Rand() * Math.PI * 2.0;
            f.SwaySpeed = 0.012 + Rand() * 0.022;
            f.SwayAmp = (0.8 + Rand() * 1.7) * (0.45 + 0.75 * f.Depth);
            f.SwayOffset = Math.Sin(f.SwayPhase) * f.SwayAmp;

            f.Twinkle = Rand() * Math.PI * 2.0;
            f.TwinkleSpeed = 0.02 + Rand() * 0.05;
            return f;
        }

        private double Rand()
        {
            return rng.NextDouble();
        }

        /// <summary>Mouse position in this overlay's DIP coordinates (called once per frame).</summary>
        public void OnMouse(double x, double y)
        {
            double vx = x - MouseX;
            double vy = y - MouseY;
            MouseX = x;
            MouseY = y;
            windX += (vx * 0.2 - windX) * 0.1;
            windY += (vy * 0.2 - windY) * 0.1;

            int idx = (int)Math.Floor(MouseX / SPACING);
            double snowY = Height - GetHeight(idx);
            if (MouseY > snowY - 30)
            {
                int from = Math.Max(0, idx - 10);
                int to = Math.Min(SnowHeight.Length, idx + 10);
                for (int i = from; i < to; i++)
                {
                    int d = Math.Abs(i - idx);
                    if (SnowHeight[i] > 0)
                    {
                        SnowHeight[i] = Math.Max(0, SnowHeight[i] - (10 - d) * 0.5);
                    }
                }
            }
        }

        public double GetHeight(int idx)
        {
            if (idx < 0 || idx >= SnowHeight.Length) return 0;
            return SnowHeight[idx];
        }

        // ---------------------------------------------------------------------
        // Window edge snow
        // ---------------------------------------------------------------------

        /// <summary>Creates (or resizes) the bucket array of a ledge.</summary>
        public static void EnsureBuckets(LedgeView ledge, int buckets)
        {
            if (buckets < 2) buckets = 2;
            if (ledge.Heights == null)
            {
                ledge.Heights = new double[buckets];
                return;
            }
            if (ledge.Heights.Length == buckets) return;

            double[] grown = new double[buckets];
            int copy = Math.Min(buckets, ledge.Heights.Length);
            Array.Copy(ledge.Heights, grown, copy);
            ledge.Heights = grown;
        }

        /// <summary>
        /// Adds snow where a flake hit the ledge. The snow concentrates at the impact point and
        /// then slumps downhill, so a ledge builds drifting mounds instead of a flat white bar.
        /// </summary>
        public void LedgeDeposit(LedgeView ledge, double x, double amount)
        {
            if (ledge == null || ledge.Heights == null || ledge.Heights.Length < 2) return;

            int n = ledge.Heights.Length;
            int i = (int)Math.Floor((x - ledge.Left) / SPACING);
            if (i < 0 || i >= n) return;

            ledge.Heights[i] += amount;
            if (i > 0) ledge.Heights[i - 1] += amount * 0.3;
            if (i < n - 1) ledge.Heights[i + 1] += amount * 0.3;

            RelaxLedge(ledge);
        }

        /// <summary>
        /// Enforces the angle of repose on a ledge. Snow above the limit is pushed downhill;
        /// the corners taper off because there is nothing to rest on out there.
        /// </summary>
        public void RelaxLedge(LedgeView ledge)
        {
            if (ledge == null || ledge.Heights == null) return;
            double[] h = ledge.Heights;
            int n = h.Length;
            if (n < 2) return;

            for (int pass = 0; pass < 2; pass++)
            {
                bool changed = false;
                for (int i = 0; i < n - 1; i++)
                {
                    double diff = h[i] - h[i + 1];
                    if (diff > LedgeSlope)
                    {
                        double move = (diff - LedgeSlope) * 0.5;
                        h[i] -= move;
                        h[i + 1] += move;
                        changed = true;
                    }
                    else if (diff < -LedgeSlope)
                    {
                        double move = (-diff - LedgeSlope) * 0.5;
                        h[i] += move;
                        h[i + 1] -= move;
                        changed = true;
                    }
                }
                if (!changed) break;
            }

            // The window corners: outside of them there is no ledge to rest on.
            if (h[0] > LedgeSlope)
            {
                double lost = h[0] - LedgeSlope;
                h[0] = LedgeSlope;
                ledge.PendingSpill += lost;
                ledge.PendingSpillEdge = ledge.Left;
                ledge.PendingSpillDir = -1;
            }
            if (h[n - 1] > LedgeSlope)
            {
                double lost = h[n - 1] - LedgeSlope;
                h[n - 1] = LedgeSlope;
                ledge.PendingSpill += lost;
                ledge.PendingSpillEdge = ledge.Right;
                ledge.PendingSpillDir = 1;
            }

            for (int i = 0; i < n; i++)
            {
                if (h[i] > MaxDepth) h[i] = MaxDepth;
                if (h[i] < 0) h[i] = 0;
            }
        }

        /// <summary>
        /// Re-maps the snow of a ledge after the window was resized. Snow keeps its place in the
        /// world, so it slides out of the window when the window gets shorter and drops off.
        /// </summary>
        public void LedgeReflow(LedgeView ledge, double newLeft, double newRight)
        {
            if (ledge == null || ledge.Heights == null) return;

            double[] old = ledge.Heights;
            int oldN = old.Length;
            int newN = (int)Math.Ceiling((newRight - newLeft) / SPACING) + 1;
            if (newN < 2) newN = 2;

            double before = 0;
            for (int i = 0; i < oldN; i++) before += old[i];

            // Bucket i of the new array samples the old array at i + shift buckets, which keeps
            // every flake of snow at the same position in the world.
            double shift = (newLeft - ledge.Left) / SPACING;
            double[] resized = new double[newN];
            for (int i = 0; i < newN; i++)
            {
                double pos = i + shift;
                int i0 = (int)Math.Floor(pos);
                double frac = pos - i0;
                double a = i0 >= 0 && i0 < oldN ? old[i0] : 0.0;
                int i1 = i0 + 1;
                double b = i1 >= 0 && i1 < oldN ? old[i1] : 0.0;
                resized[i] = a + (b - a) * frac;
            }

            double after = 0;
            for (int i = 0; i < newN; i++) after += resized[i];

            ledge.Heights = resized;
            ledge.Left = newLeft;
            ledge.Right = newRight;

            double lost = before - after;
            if (lost > 0)
            {
                ledge.PendingSpill += lost;
                if (newRight <= ledge.Left + SPACING)
                {
                    ledge.PendingSpillEdge = ledge.Right;
                    ledge.PendingSpillDir = 1;
                }
                else
                {
                    ledge.PendingSpillEdge = ledge.Left;
                    ledge.PendingSpillDir = -1;
                }
            }
        }

        /// <summary>
        /// Shakes part of the snow off a window that was moved.
        ///
        /// The snow rests on the ledge, so it lags behind the movement: dragged sideways it
        /// slides off the trailing edge, and when the window sinks the snow is left behind and
        /// drops. Only the part that the movement actually throws off is released, the rest
        /// stays on the ledge and builds up again.
        /// </summary>
        /// <param name="moveDx">How far the ledge travelled sideways (DIP).</param>
        /// <param name="moveDy">How far the ledge travelled downwards (DIP).</param>
        public void LedgeShed(LedgeView ledge, double moveDx, double moveDy)
        {
            if (ledge == null || ledge.Heights == null || ledge.Heights.Length == 0) return;

            double total = 0;
            for (int i = 0; i < ledge.Heights.Length; i++) total += ledge.Heights[i];
            if (total <= 0.01) return;

            double down = Math.Max(0.0, moveDy);
            double side = Math.Abs(moveDx);
            double travel = down * 1.1 + side * 0.45;
            if (travel < 0.8) return;

            double fraction = travel * 0.10;
            if (fraction > 0.55) fraction = 0.55;
            if (fraction < 0.07) fraction = 0.07;

            double lost = total * fraction;
            for (int i = 0; i < ledge.Heights.Length; i++) ledge.Heights[i] *= (1.0 - fraction);

            double throwX;
            double throwY;
            if (down > 0.4)
            {
                // The window sank away from the snow: it simply drops.
                throwX = (Rand() - 0.5) * 0.7 - moveDx * 0.5;
                throwY = 0.05 + Rand() * 0.3;
            }
            else
            {
                // The snow lags behind and is thrown against the direction of travel.
                throwX = -moveDx * 1.5 + (Rand() - 0.5) * 0.5;
                throwY = -0.25 - Rand() * 0.45;
            }

            SpawnShedParticles(ledge, lost, throwX, throwY);
        }

        /// <summary>
        /// Drops the whole pile of a ledge, used when the window is closed or leaves the screen.
        /// </summary>
        public void LedgeDrop(LedgeView ledge)
        {
            if (ledge == null) return;
            if (ledge.Heights != null && ledge.Heights.Length > 0)
            {
                double total = 0;
                for (int i = 0; i < ledge.Heights.Length; i++) total += ledge.Heights[i];
                if (total > 0.01)
                {
                    SpawnShedParticles(ledge, total, (Rand() - 0.5) * 0.6, -0.1 - Rand() * 0.3);
                }
            }
            ledge.Heights = new double[0];
            ledge.PendingSpill = 0;
        }

        /// <summary>Turns a lump of snow into a burst of falling particles.</summary>
        private void SpawnShedParticles(LedgeView ledge, double amount, double throwX, double throwY)
        {
            int count = (int)(2 + amount * 2.4);
            if (count > 26) count = 26;
            if (count < 2) count = 2;

            double width = Math.Max(1.0, ledge.Right - ledge.Left);
            double depth = Math.Min(amount, MaxDepth);

            for (int i = 0; i < count; i++)
            {
                Particle p = new Particle();
                p.X = ledge.Left + Rand() * width;
                p.Y = ledge.Top - Rand() * depth;
                p.VX = throwX * (0.35 + Rand() * 0.75) + (Rand() - 0.5) * 0.5;
                p.VY = throwY * (0.35 + Rand() * 0.75) + (Rand() - 0.5) * 0.35;
                p.R = 0.6 + Rand() * 1.5;
                p.Life = 1;
                p.Decay = 0.011;
                Particles.Add(p);
            }
        }

        /// <summary>Turns the accumulated spill of a ledge into falling particles.</summary>
        public void ReleaseSpill(LedgeView ledge)
        {
            if (ledge == null) return;
            if (ledge.PendingSpill <= 0.001)
            {
                ledge.PendingSpill = 0;
                return;
            }

            double amount = ledge.PendingSpill;
            ledge.PendingSpill = 0;
            double edge = ledge.PendingSpillEdge;
            double dir = ledge.PendingSpillDir;

            int count = (int)(1 + amount * 1.5);
            if (count > 5) count = 5;
            if (count < 1) count = 1;

            for (int i = 0; i < count; i++)
            {
                Particle p = new Particle();
                p.X = edge + dir * Rand() * 2.5;
                p.Y = ledge.Top - Rand() * Math.Min(amount, MaxDepth);
                p.VX = dir * (0.15 + Rand() * 0.45);
                p.VY = -0.15 - Rand() * 0.35;
                p.R = 0.6 + Rand() * 1.1;
                p.Life = 1;
                p.Decay = 0.011;
                Particles.Add(p);
            }
        }

        // ---------------------------------------------------------------------
        // Simulation
        // ---------------------------------------------------------------------

        private void Respawn(Flake f)
        {
            f.R = (Settings.Size * 0.5 + Rand() * 2.0) * (0.55 + 0.6 * f.Depth);
            f.X = Rand() * Width;
            f.Y = -10;
            f.WindX = 0;
            f.WindY = 0;
            f.SwayPhase = Rand() * Math.PI * 2.0;
            f.SwayOffset = Math.Sin(f.SwayPhase) * f.SwayAmp;
        }

        public void Update()
        {
            const double FrameTime = 1.0 / 60.0;
            Time += FrameTime;

            windX *= 0.95;
            windY *= 0.95;

            // A slow ambient breeze so the whole field breathes instead of dropping straight.
            double breeze = (Math.Sin(Time * 0.021) * 0.6 + Math.Sin(Time * 0.0071 + 1.7) * 0.4) * 0.16;

            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                Particle p = Particles[i];
                p.X += p.VX;
                p.Y += p.VY;
                p.VY += 0.02;
                p.Life -= p.Decay;
                if (p.Life <= 0) Particles.RemoveAt(i);
            }
            if (Particles.Count > MaxParticles)
            {
                Particles.RemoveRange(0, Particles.Count - MaxParticles);
            }

            for (int i = 0; i < Flakes.Count; i++)
            {
                Flake f = Flakes[i];

                double dx = f.X - MouseX;
                double dy = f.Y - MouseY;
                double dist = dx * dx + dy * dy;
                if (dist < 40000)
                {
                    double k = 1 - dist / 40000;
                    f.WindX += (windX * k - f.WindX) * 0.1;
                    f.WindY += (windY * k - f.WindY) * 0.1;
                }
                else
                {
                    f.WindX *= 0.9;
                    f.WindY *= 0.9;
                }

                double previousY = f.Y;

                // Flutter: a bounded horizontal oscillation, not an ever growing drift.
                f.SwayPhase += f.SwaySpeed;
                double sway = Math.Sin(f.SwayPhase) * f.SwayAmp;
                double drift = breeze * (1.25 - 0.55 * f.Depth);

                f.X += f.VX + f.WindX + drift + (sway - f.SwayOffset);
                f.SwayOffset = sway;
                f.Y += f.VY * Settings.Speed + f.WindY;
                f.Twinkle += f.TwinkleSpeed;

                if (f.X < 0) f.X = Width;
                if (f.X > Width) f.X = 0;

                // Snow can pile up on the top edge of visible windows (topmost window wins).
                bool landedOnWindow = false;
                for (int li = 0; li < Ledges.Count; li++)
                {
                    LedgeView lv = Ledges[li];
                    if (f.X < lv.Left || f.X > lv.Right) continue;
                    if (!lv.ContainsX(f.X)) continue;
                    if (previousY < lv.Top - f.R && f.Y >= lv.Top - f.R)
                    {
                        LandOnLedge(f, lv);
                        landedOnWindow = true;
                        break;
                    }
                }
                if (landedOnWindow) continue;

                int idx = (int)Math.Floor(f.X / SPACING);
                if (idx < 0) idx = 0;
                if (idx >= SnowHeight.Length) idx = SnowHeight.Length - 1;
                double groundY = Height - GetHeight(idx);

                if (f.Y >= groundY - f.R)
                {
                    for (int p = 0; p < 2; p++)
                    {
                        Particle part = new Particle();
                        part.X = f.X + (Rand() - 0.5) * 10;
                        part.Y = groundY - Rand() * 5;
                        part.VX = (Rand() - 0.5) * 0.5;
                        part.VY = Rand() * 0.3;
                        part.R = f.R * 0.4;
                        part.Life = 1;
                        part.Decay = 0.05;
                        Particles.Add(part);
                    }

                    const int range = 3;
                    for (int j = -range; j <= range; j++)
                    {
                        int ni = idx + j;
                        if (ni >= 0 && ni < SnowHeight.Length)
                        {
                            double factor = 1 - Math.Abs(j) / (double)(range + 1);
                            // The drift on the bottom of the screen is allowed to be deeper than
                            // a ridge on a window edge: it collects from the whole sky. It has
                            // to be deep enough to show above the task bar.
                            double limit = Math.Min(Height * 0.18, MaxDepth * 4.0);
                            double v = SnowHeight[ni] + f.R * Settings.AccumulationSpeed * factor;
                            SnowHeight[ni] = Math.Min(v, limit);
                        }
                    }
                    RelaxGround(idx);

                    Respawn(f);
                }
            }

            for (int i = 0; i < Ledges.Count; i++)
            {
                LedgeView lv = Ledges[i];
                RelaxLedge(lv);
                ReleaseSpill(lv);
            }
        }

        /// <summary>Smooths the ground pile so it forms dunes instead of spikes.</summary>
        private void RelaxGround(int center)
        {
            int from = Math.Max(0, center - 6);
            int to = Math.Min(SnowHeight.Length, center + 7);
            for (int pass = 0; pass < 2; pass++)
            {
                bool changed = false;
                for (int i = from; i < to - 1; i++)
                {
                    double diff = SnowHeight[i] - SnowHeight[i + 1];
                    if (diff > 1.1)
                    {
                        double move = (diff - 1.1) * 0.5;
                        SnowHeight[i] -= move;
                        SnowHeight[i + 1] += move;
                        changed = true;
                    }
                    else if (diff < -1.1)
                    {
                        double move = (-diff - 1.1) * 0.5;
                        SnowHeight[i] += move;
                        SnowHeight[i + 1] -= move;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
        }

        /// <summary>
        /// Snow falls onto a window top edge: it sticks to the drift and a little powder
        /// bounces off.
        /// </summary>
        private void LandOnLedge(Flake f, LedgeView lv)
        {
            // The window edge collects the same snow as the ground, but it is the part the
            // user actually looks at, so it has to build up into a visible ridge within a few
            // seconds instead of a few minutes.
            double amount = f.R * Settings.AccumulationSpeed * 4.0;
            LedgeDeposit(lv, f.X, amount);

            for (int p = 0; p < 2; p++)
            {
                Particle part = new Particle();
                part.X = f.X + (Rand() - 0.5) * 8;
                part.Y = lv.Top - Rand() * 3;
                part.VX = (Rand() - 0.5) * 0.6;
                part.VY = -0.2 - Rand() * 0.4;
                part.R = f.R * 0.35;
                part.Life = 1;
                part.Decay = 0.03;
                Particles.Add(part);
            }

            Respawn(f);
        }
    }
}

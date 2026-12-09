using System;
using System.Collections.Generic;

namespace SnowEffect
{
    /// <summary>Ported 1:1 from the original renderer (index.html).</summary>
    public class SnowSettings
    {
        public int Size = 3;
        public int Quantity = 100;
        public int Speed = 2;
        public int Accumulation = 500;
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

    public class Flake
    {
        public double X, Y, R, VX, VY, WindX, WindY;
    }

    public class Particle
    {
        public double X, Y, VX, VY, R, Life;
    }

    /// <summary>A window top edge that snow can pile up on, expressed in the overlay's DIP space.</summary>
    public sealed class LedgeView
    {
        public SnowLedge Source;
        public double Left;
        public double Right;
        public double Top;
    }

    public class SnowEngine
    {
        public const double SPACING = 5.0;
        public const int MaxFlakes = 300;
        public const int MaxParticles = 50;

        public double Width;
        public double Height;
        public SnowSettings Settings;
        public readonly List<Flake> Flakes = new List<Flake>();
        public readonly List<Particle> Particles = new List<Particle>();
        public readonly List<LedgeView> Ledges = new List<LedgeView>();
        public double[] SnowHeight;

        public double MouseX = -1000;
        public double MouseY = -1000;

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
            InitFlakes();
        }

        public void InitFlakes()
        {
            int count = Math.Min(Settings.Quantity, MaxFlakes);
            Flakes.Clear();
            for (int i = 0; i < count; i++)
            {
                Flakes.Add(CreateFlake(false));
            }
        }

        private Flake CreateFlake(bool fromTop)
        {
            Flake f = new Flake();
            f.X = rng.NextDouble() * Width;
            f.Y = fromTop ? -10 : rng.NextDouble() * Height;
            f.R = Settings.Size * 0.5 + rng.NextDouble() * 2;
            f.VX = (rng.NextDouble() - 0.5) * 0.3;
            f.VY = 0.3 + rng.NextDouble() * 0.5;
            f.WindX = 0;
            f.WindY = 0;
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

        /// <summary>
        /// Snow falls onto a window top edge: accumulate on the ledge, spawn a little splash and
        /// drop the flake back in at the top of the screen.
        /// </summary>
        private void LandOnLedge(Flake f, LedgeView lv)
        {
            int buckets = lv.Source != null && lv.Source.Heights != null ? lv.Source.Heights.Length : 0;
            if (buckets > 0)
            {
                int idx = (int)Math.Floor((f.X - lv.Left) / SPACING);
                const int range = 3;
                for (int j = -range; j <= range; j++)
                {
                    int ni = idx + j;
                    if (ni < 0 || ni >= buckets) continue;
                    double factor = 1 - Math.Abs(j) / (double)(range + 1);
                    double v = lv.Source.Heights[ni] + f.R * Settings.AccumulationSpeed * factor * 1.6;
                    lv.Source.Heights[ni] = Math.Min(v, 9.0);
                }
            }

            for (int p = 0; p < 2; p++)
            {
                Particle part = new Particle();
                part.X = f.X + (Rand() - 0.5) * 10;
                part.Y = lv.Top - Rand() * 4;
                part.VX = (Rand() - 0.5) * 0.5;
                part.VY = Rand() * 0.3;
                part.R = f.R * 0.4;
                part.Life = 1;
                Particles.Add(part);
            }

            Respawn(f);
        }

        /// <summary>Snow shakes off a window that moved: turn the ledge snow into falling particles.</summary>
        public void ShedLedge(LedgeView lv)
        {
            if (lv == null || lv.Source == null || lv.Source.Heights == null) return;
            double[] heights = lv.Source.Heights;
            for (int i = 0; i < heights.Length; i++)
            {
                double h = heights[i];
                if (h <= 0.35) continue;
                double x = lv.Left + i * SPACING;
                if (x < lv.Left || x > lv.Right) continue;
                int count = 1 + (int)(h / 2.0);
                if (count > 3) count = 3;
                for (int c = 0; c < count; c++)
                {
                    Particle part = new Particle();
                    part.X = x + (Rand() - 0.5) * SPACING;
                    part.Y = lv.Top - Rand() * h;
                    part.VX = (Rand() - 0.5) * 1.4;
                    part.VY = 0.2 + Rand() * 0.8;
                    part.R = 0.7 + Rand() * 1.1;
                    part.Life = 1;
                    Particles.Add(part);
                }
                heights[i] = 0;
            }
        }

        private void Respawn(Flake f)
        {
            f.R = Settings.Size * 0.5 + Rand() * 2;
            f.X = Rand() * Width;
            f.Y = -10;
            f.WindX = 0;
            f.WindY = 0;
        }

        public void Update()
        {
            windX *= 0.95;
            windY *= 0.95;

            for (int i = Particles.Count - 1; i >= 0; i--)
            {
                Particle p = Particles[i];
                p.X += p.VX;
                p.Y += p.VY;
                p.VY += 0.02;
                p.Life -= 0.05;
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
                f.X += f.VX + f.WindX;
                f.Y += f.VY * Settings.Speed + f.WindY;

                if (f.X < 0) f.X = Width;
                if (f.X > Width) f.X = 0;

                // Snow can pile up on the top edge of visible windows (topmost window wins).
                bool landedOnWindow = false;
                for (int li = 0; li < Ledges.Count; li++)
                {
                    LedgeView lv = Ledges[li];
                    if (f.X < lv.Left || f.X > lv.Right) continue;
                    if (previousY < lv.Top - f.R && f.Y >= lv.Top - f.R)
                    {
                        LandOnLedge(f, lv);
                        landedOnWindow = true;
                        break;
                    }
                }
                if (landedOnWindow) continue;

                int idx = (int)Math.Floor(f.X / SPACING);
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
                        Particles.Add(part);
                    }

                    const int range = 3;
                    for (int j = -range; j <= range; j++)
                    {
                        int ni = idx + j;
                        if (ni >= 0 && ni < SnowHeight.Length)
                        {
                            double factor = 1 - Math.Abs(j) / (double)(range + 1);
                            double limit = Height * 0.4;
                            double v = SnowHeight[ni] + f.R * Settings.AccumulationSpeed * factor;
                            SnowHeight[ni] = Math.Min(v, limit);
                        }
                    }

                    f.R = Settings.Size * 0.5 + Rand() * 2;
                    f.X = Rand() * Width;
                    f.Y = -10;
                    f.WindX = 0;
                    f.WindY = 0;
                }
            }
        }
    }
}
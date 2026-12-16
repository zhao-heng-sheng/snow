using System;
using System.Collections.Generic;

namespace SnowEffect
{
    /// <summary>User-tunable snow parameters.</summary>
    public class SnowSettings
    {
        public int Size = 9;

        /// <summary>
        /// How much snow there is, as flakes per megapixel of surface. Snow falls over an
        /// area, so the real number of flakes follows the size of the screen: one number
        /// that fits a small laptop and a large monitor.
        /// </summary>
        public int Quantity = 100;

        public int Speed = 1;

        /// <summary>
        /// How deep the snow may pile up, in percent (0 = no snow, 100 = the deepest drift the
        /// effect allows). The physical depth is derived from it by
        /// <see cref="SnowEngine.MaxDepth"/>; the same percentage drives the ridge on the window
        /// edges and the drift on the bottom of the screen.
        /// </summary>
        public int DepthPercent = 40;

        /// <summary>How fast the snow piles up.</summary>
        public double AccumulationSpeed = 0.1;

        /// <summary>
        /// Multiplier of the cursor melting rate (1.0 = the v2.4 speed). Exposed in the settings
        /// window because how fast snow gives way to a warm cursor is a matter of taste.
        /// </summary>
        public double MeltSpeed = 4.0;

        /// <summary>
        /// Radius the cursor heats, in DIP. Larger means a wider patch of snow gives way.
        /// </summary>
        public double MeltRadius = 80.0;

        /// <summary>
        /// Whether the snow a window edge can no longer hold runs down the two ends of that
        /// edge in small lumps. Off by default: a full ridge is then simply capped, and the
        /// intake that has nowhere to go is compacted away instead of dripping past every
        /// window corner, which is quieter to look at with a dozen windows on screen.
        /// </summary>
        public bool LedgeSpill = false;

        public SnowSettings Clone()
        {
            SnowSettings s = new SnowSettings();
            s.Size = Size;
            s.Quantity = Quantity;
            s.Speed = Speed;
            s.DepthPercent = DepthPercent;
            s.AccumulationSpeed = AccumulationSpeed;
            s.MeltSpeed = MeltSpeed;
            s.MeltRadius = MeltRadius;
            s.LedgeSpill = LedgeSpill;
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

        /// <summary>0 = powder, 1 = water drop.</summary>
        public int Kind;
    }

    /// <summary>
    /// A lump of snow that let go of something (a window edge, a resize, a closed window).
    /// It falls on its own, keeps its mass, and deposits that mass again when it lands.
    /// </summary>
    public class Clump
    {
        public double X, Y, VX, VY, R, Mass, Hold, Fallen;
        public IntPtr SourceHwnd;

        /// <summary>True when the clump left over an edge and must not land on that same window.</summary>
        public bool ExitSide;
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

        /// <summary>
        /// Displayed thickness. Every renderer reads this one; physics only touches
        /// <see cref="Heights"/>. The low pass is what turns single landings into a smooth rise.
        /// </summary>
        public double[] Vis = new double[0];

        /// <summary>
        /// Displayed thickness with the rounded ends applied (<see cref="SnowLook.EndEnvelope"/>).
        /// This is what the renderers and the landing flakes use, so snow lands exactly on the
        /// surface the user sees instead of sinking into the unshaped physical ridge.
        /// </summary>
        public double[] Display = new double[0];

        /// <summary>
        /// Width of the rounded shoulder at the left / right end (DIP); 0 disables the taper for
        /// that end. An end that is off-screen keeps its full height, otherwise the snow would
        /// visibly thin out at the screen border where it actually continues.
        /// </summary>
        public double TaperLeft, TaperRight;

        /// <summary>Display velocity of the low pass, so acceleration stays bounded too.</summary>
        public double[] VisStep = new double[0];

        /// <summary>
        /// The array every renderer should draw: the shaped display curve when it exists, the
        /// plain low pass otherwise (first frames, or a ledge that was just resized).
        /// </summary>
        public double[] Shown
        {
            get { return (Display != null && Display.Length >= 2) ? Display : Vis; }
        }

        /// <summary>Sub-bucket part of the world-space lag that has not been applied yet.</summary>
        public double ShiftAccum;

        /// <summary>Snow banked at the left / right corner, waiting to fall off as one clump.</summary>
        public double CornerPendingL, CornerPendingR;

        /// <summary>Cursor heat per bucket (0..HeatMax).</summary>
        public double[] Heat = new double[0];

        /// <summary>Wetness per bucket: melted snow that has not dried yet.</summary>
        public double[] Wet = new double[0];

        /// <summary>World velocity of the snow sitting on this edge (DIP/s).</summary>
        public double VX, VY;

        /// <summary>Gap between the snow and a window that is sinking away from it (DIP).</summary>
        public double GapY;

        /// <summary>Window velocity of the previous frame, used to detect a hard upward toss.</summary>
        public double PrevWinVX, PrevWinVY;

        /// <summary>Engine time of the last upward toss (seconds).</summary>
        public double LastTossTime;

        /// <summary>Low-passed relative velocity of the snow against its window (DIP/s).</summary>
        public double RelVX;

        /// <summary>Visible horizontal spans of the top edge (DIP), flat left/right pairs.</summary>
        public double[] SpanLeft = new double[0];
        public double[] SpanRight = new double[0];
        public int SpanCount;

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

        // 节日模式的运行时调节项。默认保持旧引擎的原始行为，不写入/覆盖原 SnowSettings。
        /// <summary>水平风偏，-1 左风、0 无风、1 右风；叠加在原有微风与鼠标风之上。</summary>
        public double WindBias;
        /// <summary>是否在可见窗口顶边积雪。</summary>
        public bool AllowWindowSnow = true;
        /// <summary>是否在任务栏上方积起底部雪堆。</summary>
        public bool AllowGroundSnow = true;

        /// <summary>
        /// Angle of repose: the largest height difference (DIP) tolerated between two
        /// neighbouring buckets. Snow that is steeper than this slumps sideways, which is what
        /// turns a row of needles into a believable drift.
        /// </summary>
        public const double LedgeSlope = 0.75;

        /// <summary>Largest mass a relaxation pass may move between two buckets per frame (DIP).</summary>
        private const double RelaxStepMax = 0.2;

        /// <summary>
        /// How much mass the corner clip may hand to the bank per relaxation pass (DIP). A ridge
        /// that has reached its depth cap keeps pushing snow sideways every frame; when the clip
        /// takes the whole surplus the corners become a permanent waterfall at two fixed points
        /// (and the ridge shovels itself down), so the outlet is the part that is rate-limited.
        /// </summary>
        private const double CornerFeedMax = 0.03;

        /// <summary>Banked corner snow (DIP) that is released as one visible clump.</summary>
        private const double CornerBankRelease = 5.0;

        /// <summary>Largest height step the ground drift tolerates between two buckets (DIP).</summary>
        public const double GroundSlope = 1.1;

        // ---- shared physics constants (v2.4 design, section 11) ----
        public const double G_eff = 240.0;          // gravity for clumps and drops (DIP/s^2)
        public const double MuLedge = 0.9;          // friction carry on a window edge
        public const double V_crit = 260.0;         // relative speed that fully lowers the repose angle
        public const double SlopeMin = 0.25;        // lowest effective slope factor
        public const double GapRelease = 1.5;       // gap at which snow lets go of a sinking window (DIP)
        public const double TossAccel = 600.0;      // upward acceleration that tosses snow (DIP/s^2)
        public const double TossMaxV = 90.0;        // strongest upward toss (DIP/s)
        public const double TossMaxFrac = 0.35;     // largest share of a bucket that can be tossed
        public const double TossInterval = 0.15;    // minimum time between two tosses (s)
        public const double ClumpDrag = 0.985;      // horizontal air drag per frame
        public const double ClumpVxMax = 180.0;     // strongest horizontal clump speed (DIP/s)
        public const int MaxClumps = 160;
        public const double MinFall = 3.0;          // a clump has to fall this far before it can land again
        public const double LandGround = 0.85;      // share of a clump that stays on the ground
        public const double LandLedge = 0.90;       // share of a clump that stays on a window edge
        public const double HoldStagger = 0.02;     // release stagger when a whole pile is dropped (s)

        // melting
        public const double HeatRise = 0.35;
        public const double HeatTau = 0.45;
        public const double HeatMax = 1.5;
        // Snow depth (DIP) melted per second at full heat, per unit of the melt-speed
        // setting. Calibrated against the default speed of 4 on the default 80 DIP radius:
        // 440 DIP/s at the centre, which clears a 40% ridge in about half a second (the wide
        // patch lets the neighbours slump in as well, so the centre empties twice as fast as
        // the raw rate suggests). The whole 0.5..10 range stays useful: 60 DIP/s is a slow
        // drizzle of melt water, 1200 DIP/s is as fast as an eraser without looking like one.
        public const double MeltRate = 110.0;
        public const double WetTau = 0.35;
        public const double WetPerMelt = 0.5;
        public const double WetMax = 2.5;
        public const double WetSlump = 0.2;
        public const double DropFraction = 0.3;
        public const double DropGravity = 0.06;     // per frame^2

        /// <summary>
        /// The slider position where the depth curve leaves the tuned v2.4 ramp: below it the
        /// cover grows linearly from 0 to <see cref="DepthRefDip"/> DIP, above it the cover grows
        /// geometrically until 100 % is allowed to bury the whole screen (see
        /// <see cref="MaxDepth"/>).
        /// </summary>
        public const double DepthKneePercent = 40.0;

        /// <summary>
        /// Largest deposit multiplier one landing flake gets. A screen-high cover needs a lot of
        /// snow per flake to be reachable at all, but no single flake may teleport a column.
        /// </summary>
        public const double AccretionStrideMax = 24.0;

        /// <summary>
        /// The depth the per-flake deposit rate was tuned at (the v2.4 default of 16 DIP). A
        /// deeper setting collects proportionally more snow per flake, otherwise the slider
        /// would promise a thickness the sky only reaches after several minutes of watching.
        /// </summary>
        public const double DepthRefDip = 16.0;

        /// <summary>
        /// Last fraction of the limit where deposits ease in (see <see cref="AddLedgeMass"/>),
        /// so a full drift settles against its ceiling instead of snapping into it.
        /// </summary>
        public const double DepthEase = 0.12;

        /// <summary>Allowed range of the melt speed multiplier (see <see cref="SnowSettings.MeltSpeed"/>).</summary>
        public const double MeltSpeedMin = 0.5;
        public const double MeltSpeedMax = 10.0;

        /// <summary>Allowed range of the cursor heat radius (DIP, see <see cref="SnowSettings.MeltRadius"/>).</summary>
        public const double MeltRadiusMin = 20.0;
        public const double MeltRadiusMax = 200.0;

        /// <summary>
        /// How deep the snow may pile up (DIP). Taken from the settings, so the depth of the
        /// ridge and of the ground drift follow the same slider. Up to
        /// <see cref="DepthKneePercent"/> the slider keeps the tuned v2.4 ramp (40 % = 16 DIP);
        /// above the knee it grows geometrically, so 100 % means a cover as tall as the screen
        /// instead of the old 40 DIP cap.
        /// </summary>
        public double MaxDepth
        {
            get
            {
                double pct = SnowLook.Clamp(Settings.DepthPercent, 0.0, 100.0);
                if (pct <= DepthKneePercent) return DepthRefDip * pct / DepthKneePercent;
                double top = Height > DepthRefDip * 2.0 ? Height : DepthRefDip * 2.0;
                double t = (pct - DepthKneePercent) / (100.0 - DepthKneePercent);
                return DepthRefDip * Math.Pow(top / DepthRefDip, t);
            }
        }

        /// <summary>
        /// How much more snow one flake leaves behind than at the reference depth. This is what
        /// makes the depth slider change the thickness of the cover rather than the time it
        /// takes to build it: a 100 % ridge is not just taller than a 40 % one, it fills faster.
        /// </summary>
        public double AccretionStride
        {
            get
            {
                double stride = MaxDepth / DepthRefDip;
                if (stride > AccretionStrideMax) stride = AccretionStrideMax;
                return stride > 1.0 ? stride : 1.0;
            }
        }

        /// <summary>Melting rate in DIP/s at full heat, after the user multiplier.</summary>
        public double MeltRateEffective
        {
            get { return MeltRate * SnowLook.Clamp(Settings.MeltSpeed, MeltSpeedMin, MeltSpeedMax); }
        }

        /// <summary>Radius the cursor heats (DIP), after the user setting.</summary>
        public double MeltRadiusEffective
        {
            get { return SnowLook.Clamp(Settings.MeltRadius, MeltRadiusMin, MeltRadiusMax); }
        }

        public double Width;
        public double Height;
        public SnowSettings Settings;
        public readonly List<Flake> Flakes = new List<Flake>();
        public readonly List<Particle> Particles = new List<Particle>();
        public readonly List<LedgeView> Ledges = new List<LedgeView>();

        /// <summary>Lumps of snow that let go of a window and are falling on their own.</summary>
        public readonly List<Clump> Clumps = new List<Clump>();

        // Shedding ledger. Released == Landed + Lost + whatever is still in the air.
        public double ShedReleased;
        public double ShedLanded;
        public double ShedLost;

        /// <summary>Largest horizontal clump launch speed seen so far (DIP/s).</summary>
        public double MaxClumpVx;

        /// <summary>Most negative (upward) clump launch speed seen so far (DIP/s).</summary>
        public double MinClumpVy;

        /// <summary>Total snow melted by the cursor, in DIP*bucket (used by the acceptance tests).</summary>
        public double MeltedMass;
        public double RelCorner, RelLag, RelCap, RelGap, RelToss, RelReflow;

        /// <summary>
        /// Mass taken off the ends of full ridges and compacted away instead of shed, because
        /// <see cref="SnowSettings.LedgeSpill"/> is off (test aid, not part of the shed ledger).
        /// </summary>
        public double RelAbsorb;

        /// <summary>Released mass that left the left / right half of its ridge (test aid).</summary>
        public double ShedReleasedLeft;
        public double ShedReleasedRight;

        /// <summary>Mass of the clumps that are still falling; used to close the ledger.</summary>
        public double ShedInFlight
        {
            get
            {
                double sum = 0;
                for (int i = 0; i < Clumps.Count; i++) sum += Clumps[i].Mass;
                return sum;
            }
        }

        /// <summary>Relative error of the shedding ledger (0 = mass is conserved).</summary>
        public double ShedLedgerError
        {
            get
            {
                if (ShedReleased <= 0.0001) return 0;
                return Math.Abs(ShedReleased - (ShedLanded + ShedLost + ShedInFlight)) / ShedReleased;
            }
        }

        /// <summary>Clears the shedding ledger so one test phase can be measured on its own.</summary>
        public void ResetShedStats(bool clearClumps)
        {
            ShedReleased = 0;
            ShedLanded = 0;
            ShedLost = 0;
            ShedReleasedLeft = 0;
            ShedReleasedRight = 0;
            MaxClumpVx = 0;
            MinClumpVy = 0;
            RelAbsorb = 0;
            if (clearClumps) Clumps.Clear();
        }
        public double[] SnowHeight;

        /// <summary>Displayed ground thickness; the renderers read this one.</summary>
        public double[] GroundVis;

        /// <summary>Display velocity of the ground low pass (bounds the acceleration).</summary>
        public double[] GroundVisStep;

        /// <summary>Cursor heat on the ground drift.</summary>
        public double[] GroundHeat;

        /// <summary>Wet film left by melting on the ground.</summary>
        public double[] GroundWet;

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
            GroundVis = new double[SnowHeight.Length];
            GroundVisStep = new double[SnowHeight.Length];
            GroundHeat = new double[SnowHeight.Length];
            GroundWet = new double[SnowHeight.Length];
            InitFlakes();
        }

        public void Resize(double width, double height)
        {
            Width = width;
            Height = height;
            SnowHeight = new double[(int)Math.Ceiling(width / SPACING) + 1];
            GroundVis = new double[SnowHeight.Length];
            GroundVisStep = new double[SnowHeight.Length];
            GroundHeat = new double[SnowHeight.Length];
            GroundWet = new double[SnowHeight.Length];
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

        /// <summary>
        /// Mouse position in this overlay's DIP coordinates (called once per frame).
        ///
        /// The cursor is a heat source, not an eraser: it injects heat into the buckets around
        /// it, and the heat then melts the snow over time (see <see cref="MeltUpdate"/>). Moving
        /// the cursor injects more than resting on the spot, which is what a warm finger does.
        /// </summary>
        public void OnMouse(double x, double y)
        {
            double dt = SnowLook.FrameDt;
            double vx = x - MouseX;
            double vy = y - MouseY;
            bool firstSample = MouseX < -900;
            MouseX = x;
            MouseY = y;
            windX += (vx * 0.2 - windX) * 0.1;
            windY += (vy * 0.2 - windY) * 0.1;

            double speed = firstSample ? 0 : Math.Sqrt(vx * vx + vy * vy) / dt;
            CursorSpeed = speed;
            // Resting on the snow is a slow melt; moving the cursor keeps feeding it heat.
            double power = 0.15 + 0.07 * Math.Min(1.0, speed / 600.0);
            double meltRadius = MeltRadiusEffective;
            // The heated patch is an ellipse: wider along the sill than it is tall down the face.
            double meltHalfWidth = meltRadius * SnowLook.MeltWidthFactor;
            double meltHalfHeight = meltRadius * SnowLook.MeltHeightFactor;

            // Ground drift near the cursor.
            if (GroundHeat != null && GroundHeat.Length == SnowHeight.Length && SnowHeight.Length > 1)
            {
                int idx = (int)Math.Floor(x / SPACING);
                if (idx >= 0 && idx < SnowHeight.Length)
                {
                    double snowY = Height - SnowHeight[idx];
                    if (y > snowY - meltHalfHeight && y < Height + 10)
                    {
                        int radius = (int)Math.Ceiling(meltHalfWidth / SPACING) + 1;
                        int from = Math.Max(0, idx - radius);
                        int to = Math.Min(SnowHeight.Length, idx + radius + 1);
                        for (int i = from; i < to; i++)
                        {
                            double bucketX = (i + 0.5) * SPACING;
                            double kernel = SnowLook.MeltKernel((bucketX - x) / meltHalfWidth);
                            if (kernel <= 0) continue;
                            GroundHeat[i] += power * kernel * dt / HeatRise;
                            if (GroundHeat[i] > HeatMax) GroundHeat[i] = HeatMax;
                        }
                    }
                }
            }

            // Ridges on the window edges: the cursor heats the part of the edge it hovers over.
            for (int li = 0; li < Ledges.Count; li++)
            {
                LedgeView lv = Ledges[li];
                if (lv.Heights == null || lv.Heat == null) continue;
                if (!lv.ContainsX(x)) continue;
                int idx = (int)Math.Floor((x - lv.Left) / SPACING);
                if (idx < 0 || idx >= lv.Heights.Length) continue;
                double top = lv.Top - lv.Heights[idx] * 0.5;
                if (Math.Abs(y - top) > meltHalfHeight) continue;

                int radius = (int)Math.Ceiling(meltHalfWidth / SPACING) + 1;
                int from = Math.Max(0, idx - radius);
                int to = Math.Min(lv.Heights.Length, idx + radius + 1);
                for (int i = from; i < to; i++)
                {
                    double bucketX = lv.Left + (i + 0.5) * SPACING;
                    // Only the part of the sill the user can actually see can be warmed: the rest
                    // is behind another window, so a cursor hovering over that window has no
                    // business melting snow it is not touching.
                    if (!lv.ContainsX(bucketX)) continue;
                    double kernel = SnowLook.MeltKernel((bucketX - x) / meltHalfWidth);
                    if (kernel <= 0) continue;
                    lv.Heat[i] += power * kernel * dt / HeatRise;
                    if (lv.Heat[i] > HeatMax) lv.Heat[i] = HeatMax;
                }
            }
        }

        /// <summary>Current cursor speed in DIP/s, used by the heat model and the debug log.</summary>
        public double CursorSpeed;

        public double GetHeight(int idx)
        {
            if (idx < 0 || idx >= SnowHeight.Length) return 0;
            return SnowHeight[idx];
        }

        // ---------------------------------------------------------------------
        // Window edge snow
        // ---------------------------------------------------------------------

        /// <summary>Creates (or resizes) the bucket arrays of a ledge.</summary>
        public static void EnsureBuckets(LedgeView ledge, int buckets)
        {
            if (buckets < 2) buckets = 2;
            if (ledge.Heights == null) ledge.Heights = new double[0];
            if (ledge.Vis == null) ledge.Vis = new double[0];
            if (ledge.Display == null) ledge.Display = new double[0];
            if (ledge.VisStep == null) ledge.VisStep = new double[0];
            if (ledge.Heat == null) ledge.Heat = new double[0];
            if (ledge.Wet == null) ledge.Wet = new double[0];

            if (ledge.Heights.Length != buckets)
            {
                ledge.Heights = Grow(ledge.Heights, buckets);
                ledge.Vis = Grow(ledge.Vis, buckets);
                ledge.Display = Grow(ledge.Display, buckets);
                ledge.VisStep = Grow(ledge.VisStep, buckets);
                ledge.Heat = Grow(ledge.Heat, buckets);
                ledge.Wet = Grow(ledge.Wet, buckets);
                // A resized array is not a smooth transition: snap instead of chasing.
                Array.Copy(ledge.Heights, ledge.Vis, buckets);
                Array.Copy(ledge.Vis, ledge.Display, buckets);
                Array.Clear(ledge.VisStep, 0, buckets);
                ledge.ShiftAccum = 0;
                ledge.CornerPendingL = 0;
                ledge.CornerPendingR = 0;
            }
        }

        private static double[] Grow(double[] source, int length)
        {
            if (source != null && source.Length == length) return source;
            double[] grown = new double[length];
            if (source != null) Array.Copy(source, grown, Math.Min(length, source.Length));
            return grown;
        }

        /// <summary>
        /// Adds snow where a flake hit the ledge. The deposit is spread over a soft bump of
        /// neighbouring buckets (+-2) instead of a single step, so one flake makes a gentle
        /// swell rather than a needle. A soft saturation makes the pile approach the depth
        /// limit instead of hitting a hard ceiling.
        /// </summary>
        public void LedgeDeposit(LedgeView ledge, double x, double amount)
        {
            if (ledge == null || ledge.Heights == null || ledge.Heights.Length < 2) return;

            int n = ledge.Heights.Length;
            int i = (int)Math.Floor((x - ledge.Left) / SPACING);
            if (i < 0 || i >= n) return;

            double total = amount;
            // Big lumps get a wider footprint: a clump that slides off a whole window edge
            // carries far more snow than a single flake, and squeezing it into the flake kernel
            // would spike the ridge instead of adding to it.
            int half = SnowLook.DepositHalfWidth(amount, 2, 14);
            for (int j = -half; j <= half; j++)
            {
                int idx = i + j;
                if (idx < 0 || idx >= n) continue;
                AddLedgeMass(ledge, idx, total * SnowLook.DepositKernel(j, half));
            }

            RelaxLedge(ledge, LedgeSlope);
        }

        private void AddLedgeMass(LedgeView ledge, int index, double add)
        {
            double limit = MaxDepth;
            if (limit <= 0.01 || add <= 0) return;
            double h = ledge.Heights[index];
            if (h >= limit) return;
            h += add * EaseFactor(h, limit);
            ledge.Heights[index] = Math.Min(h, limit);
        }

        /// <summary>
        /// Deposit scale near the ceiling. A pile takes snow at full rate until it is close to
        /// the limit and only the last <see cref="DepthEase"/> eases in. The earlier linear
        /// factor (1 - h / limit) halved the rate at half depth and made the upper range crawl,
        /// which read as "the depth slider stopped raising the snow".
        /// </summary>
        private static double EaseFactor(double height, double limit)
        {
            if (limit <= 0.0) return 0.0;
            double room = 1.0 - height / limit;
            if (room <= 0.0) return 0.0;
            return room < DepthEase ? room / DepthEase : 1.0;
        }

        /// <summary>
        /// Enforces the angle of repose on a ledge. Snow above the limit is pushed downhill;
        /// the corners taper off because there is nothing to rest on out there. Wet snow
        /// slumps more easily, which rounds a melted crater instead of leaving a hole.
        /// </summary>
        public void RelaxLedge(LedgeView ledge, double slope)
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
                    double limit = slope;
                    double diff = h[i] - h[i + 1];
                    if (diff > limit)
                    {
                        double move = Math.Min((diff - limit) * 0.5, RelaxStepMax);
                        h[i] -= move;
                        h[i + 1] += move;
                        changed = true;
                    }
                    else if (diff < -limit)
                    {
                        double move = Math.Min((-diff - limit) * 0.5, RelaxStepMax);
                        h[i] += move;
                        h[i + 1] -= move;
                        changed = true;
                    }
                }
                if (!changed) break;
            }

            // The window corners: outside of them there is no ledge to rest on. The surplus has
            // to leave, otherwise the intake keeps inflating the ends until the ridge collapses
            // into a blob over each window corner; what is a matter of taste is whether it
            // leaves visibly. With LedgeSpill on it is banked and released as small lumps from a
            // stretch of air just outside each end; with it off (the default) the same intake is
            // taken as compaction, so a full ridge simply sits there and nothing drips past the
            // corners of every window on screen.
            bool spill = Settings.LedgeSpill;
            double cornerLimit = slope;
            if (h[0] > cornerLimit)
            {
                // The outlet, not the slope, is what has to be slow: the corner only hands over
                // CornerFeedMax of mass per pass, so a full ridge keeps its profile instead of
                // shovelling the whole surplus off both ends every frame.
                double take = Math.Min(h[0] - cornerLimit, CornerFeedMax);
                h[0] -= take;
                if (spill) ledge.CornerPendingL += take;
                else RelAbsorb += take;
            }
            if (h[n - 1] > cornerLimit)
            {
                double take = Math.Min(h[n - 1] - cornerLimit, CornerFeedMax);
                h[n - 1] -= take;
                if (spill) ledge.CornerPendingR += take;
                else RelAbsorb += take;
            }
            if (spill)
            {
                // A full ridge has to get rid of whatever the snowfall keeps adding, so the mass
                // is fixed by the intake; what the eye reacts to is the shape of the outlet.
                // Dribbling it off one fixed point per corner reads as a faucet, so the surplus
                // leaves from a stretch of air just outside each end, in small staggered lumps.
                // Releasing it inside the footprint would pile the ground under the window
                // instead of beside it.
                double zone = (ledge.Right - ledge.Left) * 0.12;
                if (zone > 90.0) zone = 90.0;
                if (zone < 12.0) zone = 12.0;
                if (ledge.CornerPendingL > CornerBankRelease)
                {
                    double mass = ledge.CornerPendingL;
                    ledge.CornerPendingL = 0;
                    RelCorner += mass;
                    SpillCorner(ledge, mass, true, zone);
                }
                if (ledge.CornerPendingR > CornerBankRelease)
                {
                    double mass = ledge.CornerPendingR;
                    ledge.CornerPendingR = 0;
                    RelCorner += mass;
                    SpillCorner(ledge, mass, false, zone);
                }
            }
            else
            {
                // Turning the spill off must not leave a banked lump to drip once the setting is
                // flipped back: the pending mass is folded into the compaction count right away.
                RelAbsorb += ledge.CornerPendingL + ledge.CornerPendingR;
                ledge.CornerPendingL = 0;
                ledge.CornerPendingR = 0;
            }

            for (int i = 0; i < n; i++)
            {
                // The depth cap does not silently eat snow: the excess becomes a clump at the
                // bucket it was pushed out of, so the ledger stays closed.
                if (h[i] > MaxDepth)
                {
                    double lost = h[i] - MaxDepth;
                    if (lost > 0.5)
                    {
                        h[i] = MaxDepth;
                        RelCap += lost; ReleaseClump(ledge, ledge.Left + (i + 0.5 + (Rand() - 0.5) * 0.8) * SPACING, ledge.Top + Rand() * 2.0, lost, ledge.VX * 0.3 + (Rand() - 0.5) * 10.0, 3.0 + Rand() * 4.0);
                    }
                }
                if (h[i] < 0) h[i] = 0;
            }
        }

/// <summary>
        /// Re-maps the snow of a ledge after the window was resized. Snow keeps its place in the
        /// world: what ends up outside the new edge is released as a clump at that position,
        /// the rest is interpolated onto the new bucket grid.
        /// </summary>
        public void LedgeReflow(LedgeView ledge, double newLeft, double newRight)
        {
            if (ledge == null || ledge.Heights == null) return;

            double[] old = ledge.Heights;
            int oldN = old.Length;
            double oldLeft = ledge.Left;
            int newN = (int)Math.Ceiling((newRight - newLeft) / SPACING) + 1;
            if (newN < 2) newN = 2;

            double before = 0;
            for (int i = 0; i < oldN; i++) before += old[i];

            // 1) Everything whose world position is outside the new edge falls off, at the
            //    position it actually occupied (no hard-coded spill direction).
            double released = 0;
            for (int i = 0; i < oldN; i++)
            {
                if (old[i] <= 0.001) continue;
                double worldX = oldLeft + (i + 0.5) * SPACING;
                if (worldX >= newLeft - 0.5 * SPACING && worldX <= newRight + 0.5 * SPACING) continue;
                released += old[i];
                ReleaseClump(ledge, worldX, ledge.Top, old[i], 0.0, 0.0);
                old[i] = 0;
            }

            // 2) Remaining snow keeps its world position: bucket i of the new array samples the
            //    old array at i + shift.
            double shift = (newLeft - oldLeft) / SPACING;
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

            // 3) Interpolation can lose a little mass at the ends; release the difference so
            //    nothing disappears from the ledger.
            double residual = before - released - after;
            if (residual > 0.05)
            {
                ReleaseClump(ledge, newLeft, ledge.Top, residual, 0.0, 0.0);
            }
            else if (residual < -0.05)
            {
                // Interpolation created mass; scale it away instead of adding snow from nothing.
                double scale = (before - released) / after;
                for (int i = 0; i < newN; i++) resized[i] *= scale;
            }

            ledge.Heights = resized;
            ledge.Vis = (double[])resized.Clone();
            ledge.Display = (double[])resized.Clone();
            ledge.VisStep = new double[resized.Length];
            ledge.ShiftAccum = 0;
            ledge.CornerPendingL = 0;
            ledge.CornerPendingR = 0;
            ledge.Heat = new double[resized.Length];
            ledge.Wet = new double[resized.Length];
            ledge.Left = newLeft;
            ledge.Right = newRight;
        }

        /// <summary>
        /// Physical shedding: the snow has inertia and friction, so it lags behind a moving
        /// window. While it lags it is re-mapped in world coordinates, the trailing edge slides
        /// off and is released as a clump at its real position. Sinking windows leave the snow
        /// hanging until the gap is big enough; a hard upward jerk tosses part of it up.
        /// </summary>
        public void LedgeSlide(LedgeView ledge, double moveDx, double moveDy, double dt)
        {
            if (ledge == null || ledge.Heights == null || ledge.Heights.Length == 0) return;
            if (dt <= 0) dt = SnowLook.FrameDt;

            double total = 0;
            for (int i = 0; i < ledge.Heights.Length; i++) total += ledge.Heights[i];

            double wvx = moveDx / dt;
            double wvy = moveDy / dt;

            // 1) Friction carry: the snow is dragged along, but only with limited acceleration.
            double aF = MuLedge * G_eff;
            double dv = SnowLook.Clamp(wvx - ledge.VX, -aF * dt, aF * dt);
            ledge.VX += dv;
            double lag = (wvx - ledge.VX) * dt;

            // 2) World-space re-map of what is left behind.
            if (Math.Abs(lag) > 0.01 && total > 0.01)
            {
                ApplyLag(ledge, lag);
            }

            // 3) Inertial slumping: a sustained relative movement lowers the angle of repose, so the
            //    pile spreads out while it slides. A vibrating window has no sustained relative
            //    velocity, so shaking it does not make the pile creep.
            ledge.RelVX += ((wvx - ledge.VX) - ledge.RelVX) * 0.08;
            double slip = Math.Abs(ledge.RelVX);
            double sEff = LedgeSlope * SnowLook.Clamp(1.0 - slip / V_crit, SlopeMin, 1.0);
            RelaxLedge(ledge, sEff);

            // 4) Vertical: the snow rides a supported window. It only separates when the window
            //    accelerates downward faster than gravity can follow (gap grows) or when the
            //    window jerks upward hard enough to throw the loose snow up.
            double accel = (wvy - ledge.PrevWinVY) / dt;
            if (wvy > 0 && accel > G_eff)
            {
                ledge.VY = Math.Min(wvy, ledge.VY + G_eff * dt);
                ledge.GapY += (wvy - ledge.VY) * dt;
                if (ledge.GapY > GapRelease)
                {
                    double share = Math.Min(1.0, ledge.GapY * 0.6 / Math.Max(0.5, MaxDepth));
                    for (int i = 0; i < ledge.Heights.Length; i++)
                    {
                        double h = ledge.Heights[i];
                        if (h <= 0.01) continue;
                        double rel = h * share;
                        if (rel <= 0.01) continue;
                        ledge.Heights[i] = h - rel;
                        ReleaseClump(ledge, ledge.Left + (i + 0.5) * SPACING, ledge.Top - h * 0.5,
                            rel, ledge.VX, ledge.VY);
                    }
                    ledge.GapY = 0;
                }
            }
            else
            {
                ledge.VY = wvy;
                ledge.GapY = 0;
                if (accel > TossAccel && Time - ledge.LastTossTime >= TossInterval)
                {
                    ledge.LastTossTime = Time;
                    for (int i = 0; i < ledge.Heights.Length; i++)
                    {
                        double h = ledge.Heights[i];
                        if (h <= 0.01) continue;
                        double rel = h * TossMaxFrac;
                        ledge.Heights[i] = h - rel;
                        double up = Math.Max(-TossMaxV, wvy * 0.5);
                        ReleaseClump(ledge, ledge.Left + (i + 0.5) * SPACING, ledge.Top - h * 0.5,
                            rel, ledge.VX, up);
                    }
                }
            }

            ledge.PrevWinVX = wvx;
            ledge.PrevWinVY = wvy;
        }

        /// <summary>
        /// Shifts the bucket content against the window movement so the snow keeps its world
        /// position. Only whole buckets are shifted: a sub-bucket lag is carried over to the
        /// next frame, which keeps a vibrating window from smearing (and slowly losing) the
        /// pile through repeated fractional resampling. Whatever moves past the edge is
        /// released as a clump at that edge.
        /// </summary>
        private void ApplyLag(LedgeView ledge, double lag)
        {
            ledge.ShiftAccum += lag;
            int steps = (int)(ledge.ShiftAccum / SPACING);
            if (steps == 0) return;
            ledge.ShiftAccum -= steps * SPACING;

            double[] h = ledge.Heights;
            double[] vis = ledge.Vis;
            double[] heat = ledge.Heat;
            double[] wet = ledge.Wet;
            int n = h.Length;
            int move = Math.Abs(steps);
            double released = 0;

            if (move >= n)
            {
                for (int i = 0; i < n; i++) released += h[i];
                Array.Clear(h, 0, n);
                Array.Clear(vis, 0, n);
                Array.Clear(heat, 0, n);
                Array.Clear(wet, 0, n);
            }
            else if (steps > 0)
            {
                for (int i = 0; i < move; i++) released += h[i];
                ShiftLeft(h, move, n);
                ShiftLeft(vis, move, n);
                ShiftLeft(heat, move, n);
                ShiftLeft(wet, move, n);
            }
            else
            {
                for (int i = n - move; i < n; i++) released += h[i];
                ShiftRight(h, move, n);
                ShiftRight(vis, move, n);
                ShiftRight(heat, move, n);
                ShiftRight(wet, move, n);
            }
            Array.Clear(ledge.VisStep, 0, ledge.VisStep.Length);

            if (released > 0.02)
            {
                double x = steps > 0 ? ledge.Left - 1.5 : ledge.Right + 1.5;
                double thickness = Math.Min(MaxDepth, released / Math.Max(1, move));
                RelLag += released; ReleaseClumpSide(ledge, x, ledge.Top + 1.0, released, ledge.VX, ledge.VY);
            }
        }

        private static void ShiftLeft(double[] values, int move, int n)
        {
            Array.Copy(values, move, values, 0, n - move);
            Array.Clear(values, n - move, move);
        }

        private static void ShiftRight(double[] values, int move, int n)
        {
            Array.Copy(values, 0, values, move, n - move);
            Array.Clear(values, 0, move);
        }

        /// <summary>Releases one lump at a world position and books it in the ledger.</summary>
        public void ReleaseClump(LedgeView ledge, double x, double y, double mass, double vx, double vy)
        {
            if (mass <= 0.001) return;
            if (ledge != null)
            {
                double middle = (ledge.Left + ledge.Right) * 0.5;
                if (x < middle) ShedReleasedLeft += mass;
                else ShedReleasedRight += mass;
            }
            SpawnClump(x, y, mass, vx, vy, ledge == null ? IntPtr.Zero : ledge.Hwnd, 0.0);
        }

        /// <summary>Releases a lump that slid over an edge; it can never land on its source window.</summary>
        public void ReleaseClumpSide(LedgeView ledge, double x, double y, double mass, double vx, double vy)
        {
            ReleaseClumpSide(ledge, x, y, mass, vx, vy, 0.0);
        }

        /// <summary>
        /// Hands the banked corner surplus over as a short trickle instead of one boulder. The
        /// surplus is split into grains of about a gram, each starting a few hundredths of a
        /// second after the one before and along a stretch of air just outside the end, so the
        /// end reads as snow running off rather than a rock being pushed over the edge. The
        /// grains are scaled to add up to <paramref name="mass"/>, so the shed ledger stays closed.
        /// </summary>
        private void SpillCorner(LedgeView ledge, double mass, bool left, double zone)
        {
            int grains = (int)Math.Round(mass / 0.9);
            if (grains < 3) grains = 3;
            if (grains > 10) grains = 10;
            double[] weight = new double[grains];
            double sum = 0.0;
            for (int i = 0; i < grains; i++)
            {
                weight[i] = 0.55 + Rand() * 0.9;
                sum += weight[i];
            }
            double scale = mass / sum;
            double dir = left ? -1.0 : 1.0;
            for (int i = 0; i < grains; i++)
            {
                double offset = 1.5 + Rand() * zone;
                double x = left ? ledge.Left - offset : ledge.Right + offset;
                double y = ledge.Top + 0.5 + Rand() * 2.5;
                double vx = dir * (3.0 + Rand() * 13.0);
                double vy = 4.0 + Rand() * 7.0;
                double hold = (i + Rand() * 0.9) * 0.045;
                ReleaseClumpSide(ledge, x, y, weight[i] * scale, vx, vy, hold);
            }
        }

        /// <summary>
        /// Same, with a stagger: <paramref name="hold"/> seconds before the lump starts to fall,
        /// so several releases do not drop in lockstep.
        /// </summary>
        public void ReleaseClumpSide(LedgeView ledge, double x, double y, double mass, double vx, double vy, double hold)
        {
            if (mass <= 0.001) return;
            if (ledge != null)
            {
                double middle = (ledge.Left + ledge.Right) * 0.5;
                if (x < middle) ShedReleasedLeft += mass;
                else ShedReleasedRight += mass;
            }
            Clump clump = SpawnClump(x, y, mass, vx, vy, ledge == null ? IntPtr.Zero : ledge.Hwnd, hold);
            clump.ExitSide = true;
        }

        private Clump SpawnClump(double x, double y, double mass, double vx, double vy, IntPtr source, double hold)
        {
            // Keep the clump count bounded without losing mass: merge into the nearest clump
            // that came from the same window.
            if (Clumps.Count >= MaxClumps)
            {
                Clump nearest = null;
                double best = double.MaxValue;
                for (int i = 0; i < Clumps.Count; i++)
                {
                    Clump c = Clumps[i];
                    if (c.SourceHwnd != source) continue;
                    double d = Math.Abs(c.X - x);
                    if (d < best) { best = d; nearest = c; }
                }
                if (nearest == null) nearest = Clumps[0];
                nearest.Mass += mass;
                nearest.R = ClumpRadius(nearest.Mass);
                ShedReleased += mass;
                return nearest;
            }

            Clump clump = new Clump();
            clump.X = x;
            clump.Y = y;
            clump.VX = SnowLook.Clamp(vx, -ClumpVxMax, ClumpVxMax);
            clump.VY = vy;
            clump.Mass = mass;
            clump.R = ClumpRadius(mass);
            clump.Hold = hold;
            clump.SourceHwnd = source;
            Clumps.Add(clump);
            ShedReleased += mass;
            if (Math.Abs(clump.VX) > MaxClumpVx) MaxClumpVx = Math.Abs(clump.VX);
            if (clump.VY < MinClumpVy) MinClumpVy = clump.VY;
            return clump;
        }

        private static double ClumpRadius(double mass)
        {
            double r = 0.9 + 1.9 * Math.Pow(Math.Max(0.01, mass / 8.0), 1.0 / 3.0);
            return SnowLook.Clamp(r, 0.9, 6.0);
        }

        /// <summary>
        /// Drops the whole pile of a ledge, used when the window is closed or leaves the screen.
        /// The pile is released in groups so it visibly collapses instead of exploding into dots.
        /// </summary>
        public void LedgeDrop(LedgeView ledge)
        {
            if (ledge == null) return;
            double[] h = ledge.Heights;
            if (h != null && h.Length > 0)
            {
                int n = h.Length;
                int group = (n + 39) / 40;
                if (group < 1) group = 1;
                int groupIndex = 0;
                for (int start = 0; start < n; start += group)
                {
                    double mass = 0;
                    double weighted = 0;
                    int end = Math.Min(n, start + group);
                    for (int i = start; i < end; i++)
                    {
                        mass += h[i];
                        weighted += h[i] * (i + 0.5);
                    }
                    if (mass > 0.02)
                    {
                        double cx = ledge.Left + (weighted / mass) * SPACING;
                        double thickness = Math.Min(MaxDepth, mass / group);
                        // Stagger the release along the ridge: if every group lets go in the
                        // same frame the whole pile lands at once and the ground jumps up as a
                        // single step. Releasing one group after another reads as the ridge
                        // collapsing and keeps the deposit flowing in over about a second.
                        double hold = HoldStagger * groupIndex + Rand() * HoldStagger;
                        SpawnClump(cx, ledge.Top - thickness * 0.5, mass, 0, 0, ledge.Hwnd, hold);
                    }
                    for (int i = start; i < end; i++) h[i] = 0;
                    groupIndex++;
                }
            }
            ledge.Heights = new double[0];
            ledge.Vis = new double[0];
            ledge.Display = new double[0];
            ledge.VisStep = new double[0];
            ledge.ShiftAccum = 0;
            ledge.CornerPendingL = 0;
            ledge.CornerPendingR = 0;
            ledge.Heat = new double[0];
            ledge.Wet = new double[0];
            ledge.VX = 0;
            ledge.VY = 0;
            ledge.GapY = 0;
        }

        /// <summary>Advances every falling clump and deposits it when it lands.</summary>
        private void UpdateClumps(double dt)
        {
            for (int i = Clumps.Count - 1; i >= 0; i--)
            {
                Clump c = Clumps[i];
                if (c.Hold > 0)
                {
                    c.Hold -= dt;
                    continue;
                }

                c.VY += G_eff * dt;
                double prevY = c.Y;
                c.X += c.VX * dt;
                c.Y += c.VY * dt;
                c.VX *= ClumpDrag;
                c.Fallen += c.VY * dt;

                if (c.Y - c.R > Height || c.X < -60 || c.X > Width + 60)
                {
                    ShedLost += c.Mass;
                    Clumps.RemoveAt(i);
                    continue;
                }

                // Ground first: the screen bottom is the largest catcher. The visible surface is
                // what the clump lands on, so the deposit never appears to float over the drift.
                int idx = (int)Math.Floor(c.X / SPACING);
                if (idx < 0) idx = 0;
                if (idx >= SnowHeight.Length) idx = SnowHeight.Length - 1;
                double groundY = Height - GetVis(idx);
                if (c.Y + c.R >= groundY)
                {
                    double landed = c.Mass * LandGround;
                    DepositGround(c.X, landed);
                    ShedLanded += landed;
                    ShedLost += c.Mass - landed;
                    Splash(c.X, groundY, SplashCount(c.Mass));
                    Clumps.RemoveAt(i);
                    continue;
                }

                // Then window edges: only a clump that crosses the top edge from above can land on
                // it. Snow that left over an edge can never land on the window it left, and a
                // clump cannot re-deposit itself immediately.
                bool landedOnLedge = false;
                for (int li = 0; li < Ledges.Count; li++)
                {
                    LedgeView lv = Ledges[li];
                    if (c.X < lv.Left || c.X > lv.Right) continue;
                    if (!lv.ContainsX(c.X)) continue;
                    double surface = lv.Top - LedgeSurfaceHeight(lv, c.X) - c.R;
                    if (!(prevY < surface && c.Y >= surface)) continue;
                    if (c.SourceHwnd == lv.Hwnd && (c.ExitSide || c.Fallen < MinFall)) continue;

                    double landed = c.Mass * LandLedge;
                    LedgeDeposit(lv, c.X, landed);
                    ShedLanded += landed;
                    ShedLost += c.Mass - landed;
                    Splash(c.X, surface + c.R, SplashCount(c.Mass));
                    landedOnLedge = true;
                    break;
                }
                if (landedOnLedge) Clumps.RemoveAt(i);
            }
        }

        /// <summary>
        /// Powder that sprays up when a lump lands: scaled with the lump, otherwise a whole
        /// collapsed ridge produced the same two dots as a single flake and the big deposit
        /// looked like it came out of nowhere.
        /// </summary>
        private static int SplashCount(double mass)
        {
            double n = 1.5 + Math.Sqrt(Math.Max(0.0, mass)) * 0.6;
            int count = (int)Math.Round(n);
            return count < 2 ? 2 : (count > 8 ? 8 : count);
        }

        private void Splash(double x, double y, int count)
        {
            for (int i = 0; i < count && Particles.Count < MaxParticles; i++)
            {
                Particle p = new Particle();
                p.X = x + (Rand() - 0.5) * 6;
                p.Y = y - Rand() * 2;
                p.VX = (Rand() - 0.5) * 0.6;
                p.VY = -0.1 - Rand() * 0.3;
                p.R = 0.6 + Rand() * 0.8;
                p.Life = 1;
                p.Decay = 0.035;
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
                if (p.Kind == 1)
                {
                    // Water drops fall under their own gravity and vanish when they hit the pile.
                    p.VY += DropGravity;
                    int dropIdx = (int)Math.Floor(p.X / SPACING);
                    if (dropIdx < 0) dropIdx = 0;
                    if (dropIdx >= SnowHeight.Length) dropIdx = SnowHeight.Length - 1;
                    if (p.Y >= Height - GetVis(dropIdx))
                    {
                        Particles.RemoveAt(i);
                        continue;
                    }
                }
                else
                {
                    p.VY += 0.02;
                }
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
                if (WindBias != 0.0)
                {
                    // 前景大雪花略受风，背景细雪也随风向缓慢横移；鼠标热场仍能短时盖过它。
                    drift += WindBias * 0.95 * (0.65 + 0.45 * f.Depth);
                }

                f.X += f.VX + f.WindX + drift + (sway - f.SwayOffset);
                f.SwayOffset = sway;
                f.Y += f.VY * Settings.Speed + f.WindY;
                f.Twinkle += f.TwinkleSpeed;

                if (f.X < 0) f.X = Width;
                if (f.X > Width) f.X = 0;

                // Snow can pile up on the top edge of visible windows (topmost window wins).
                bool landedOnWindow = false;
                for (int li = 0; AllowWindowSnow && li < Ledges.Count; li++)
                {
                    LedgeView lv = Ledges[li];
                    if (f.X < lv.Left || f.X > lv.Right) continue;
                    if (!lv.ContainsX(f.X)) continue;
                    // The flake has to stop on the snow that is already there, not on the bare
                    // window frame: a full ridge is 20 DIP tall, and testing against lv.Top alone
                    // let every flake fall straight through it and vanish at the glass line.
                    double surface = lv.Top - LedgeSurfaceHeight(lv, f.X) - f.R;
                    bool crossed = previousY < surface && f.Y >= surface;
                    bool buried = f.Y >= surface && f.Y <= lv.Top;
                    if (crossed || buried)
                    {
                        LandOnLedge(f, lv, surface);
                        landedOnWindow = true;
                        break;
                    }
                }
                if (landedOnWindow) continue;

                int idx = (int)Math.Floor(f.X / SPACING);
                if (idx < 0) idx = 0;
                if (idx >= SnowHeight.Length) idx = SnowHeight.Length - 1;
                double groundY = Height - GetVis(idx);

                if (f.Y >= groundY - f.R)
                {
                    if (AllowGroundSnow)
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

                        // The drift on the bottom of the screen is allowed to be deeper than a
                        // ridge on a window edge: it collects from the whole sky. The total mass
                        // per landing is the same as before, only the distribution is wider.
                        DepositGround(f.X, f.R * Settings.AccumulationSpeed * 4.0 * AccretionStride);
                        RelaxGround(idx - 6, idx + 7);
                    }

                    Respawn(f);
                }
            }

            for (int i = 0; i < Ledges.Count; i++)
            {
                LedgeView lv = Ledges[i];
                RelaxLedge(lv, LedgeSlope);
            }

            UpdateClumps(FrameTime);
            MeltUpdate();
            VisFollow();
        }

        /// <summary>
        /// Melts the snow that the cursor heated up: the heat decays exponentially, the snow
        /// loses height at MeltRate * heat, the melt water becomes wet film and occasionally
        /// splashes off as a drop. The wetted neighbourhood slumps more easily, so a crater
        /// closes into a rounded dip instead of a rectangular hole.
        /// </summary>
        private void MeltUpdate()
        {
            double dt = SnowLook.FrameDt;
            double cool = Math.Exp(-dt / HeatTau);
            double dry = Math.Exp(-dt / WetTau);
            double meltRate = MeltRateEffective;
            int n = SnowHeight.Length;
            int hotFrom = n, hotTo = -1;

            for (int i = 0; i < n; i++)
            {
                double heat = GroundHeat[i];
                if (heat > 0.001)
                {
                    double dh = Math.Min(SnowHeight[i], meltRate * heat * dt);
                    if (dh > 0)
                    {
                        SnowHeight[i] -= dh;
                        MeltedMass += dh;
                        GroundWet[i] += dh * WetPerMelt;
                        if (GroundWet[i] > WetMax) GroundWet[i] = WetMax;
                        if (Rand() < dh * DropFraction) SpawnDrop((i + 0.5) * SPACING, Height - SnowHeight[i]);
                    }
                }
                GroundHeat[i] = heat * cool;
                GroundWet[i] *= dry;
                if (GroundHeat[i] > 0.01)
                {
                    if (i < hotFrom) hotFrom = i;
                    if (i > hotTo) hotTo = i;
                }
            }
            if (hotTo >= hotFrom)
            {
                RelaxGround(hotFrom - 3, hotTo + 4);
            }

            for (int li = 0; li < Ledges.Count; li++)
            {
                LedgeView lv = Ledges[li];
                if (lv.Heights == null || lv.Heat == null) continue;
                if (lv.Heat.Length != lv.Heights.Length) continue;
                int wetFrom = lv.Heights.Length;
                int wetTo = -1;
                for (int i = 0; i < lv.Heights.Length; i++)
                {
                    double heat = lv.Heat[i];
                    if (heat > 0.001)
                    {
                        double dh = Math.Min(lv.Heights[i], meltRate * heat * dt);
                        if (dh > 0)
                        {
                            lv.Heights[i] -= dh;
                            MeltedMass += dh;
                            lv.Wet[i] += dh * WetPerMelt;
                            if (lv.Wet[i] > WetMax) lv.Wet[i] = WetMax;
                            if (Rand() < dh * DropFraction) SpawnDrop(lv.Left + (i + 0.5) * SPACING, lv.Top - lv.Heights[i]);
                        }
                    }
                    lv.Heat[i] = heat * cool;
                    lv.Wet[i] *= dry;
                    if (lv.Wet[i] > 0.02)
                    {
                        if (i < wetFrom) wetFrom = i;
                        if (i > wetTo) wetTo = i;
                    }
                }
                // Only the wet part slumps: letting the whole ridge relax with a low angle
                // would drain snow from far outside the cursor and turn the crater into a
                // screen-wide depression.
                if (wetTo >= wetFrom) RelaxLedgeRange(lv, wetFrom - 1, wetTo + 2, LedgeSlope);
            }
        }

        /// <summary>
        /// Angle-of-repose relaxation over a bucket range, with the wet angle reduction applied.
        /// Used by the melt crater so the slumping stays local.
        /// </summary>
        private static void RelaxLedgeRange(LedgeView ledge, int from, int to, double slope)
        {
            double[] h = ledge.Heights;
            double[] wet = ledge.Wet;
            int n = h.Length;
            if (from < 0) from = 0;
            if (to >= n) to = n - 1;
            if (to - from < 1) return;

            for (int pass = 0; pass < 2; pass++)
            {
                bool changed = false;
                for (int i = from; i < to; i++)
                {
                    double limit = slope;
                    if (wet != null && wet.Length == n)
                    {
                        double w = Math.Max(wet[i], wet[i + 1]);
                        if (w > 0) limit = slope * (1.0 - WetSlump * Math.Min(1.0, w / 1.5));
                    }
                    double diff = h[i] - h[i + 1];
                    if (diff > limit)
                    {
                        double move = Math.Min((diff - limit) * 0.5, RelaxStepMax);
                        h[i] -= move;
                        h[i + 1] += move;
                        changed = true;
                    }
                    else if (diff < -limit)
                    {
                        double move = Math.Min((-diff - limit) * 0.5, RelaxStepMax);
                        h[i] += move;
                        h[i + 1] -= move;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
        }

        private void SpawnDrop(double x, double y)
        {
            if (Particles.Count >= MaxParticles) return;
            Particle p = new Particle();
            p.X = x + (Rand() - 0.5) * 2.0;
            p.Y = y;
            p.VX = (Rand() - 0.5) * 0.4;
            p.VY = 0.15 + Rand() * 0.35;
            p.R = 0.8 + Rand() * 0.6;
            p.Life = 1;
            p.Decay = 0.04;
            p.Kind = 1;
            Particles.Add(p);
        }

        /// <summary>
        /// Upper bound of the ground drift (DIP), the same rule both paths assume. Below the
        /// depth knee the drift stops at the smaller of 18 % of the screen and four ridge depths;
        /// above it the ceiling is lifted all the way to the screen height, so a 100 % cover can
        /// bury the desktop instead of dying at a tenth of the screen.
        /// </summary>
        public double GroundLimit
        {
            get
            {
                double deep = Math.Min(Height * 0.18, MaxDepth * 4.0);
                double pct = SnowLook.Clamp(Settings.DepthPercent, 0.0, 100.0);
                if (pct <= DepthKneePercent) return deep;
                double t = (pct - DepthKneePercent) / (100.0 - DepthKneePercent);
                return deep + (Height - deep) * t;
            }
        }

        /// <summary>
        /// Adds snow to the ground drift with a wide soft kernel, then clamps it softly against
        /// the depth limit, so a full screen becomes an asymptotic plateau instead of a flat top.
        /// </summary>
        public void DepositGround(double x, double amount)
        {
            int n = SnowHeight.Length;
            if (n < 2 || amount <= 0) return;
            int center = (int)Math.Floor(x / SPACING);
            if (center < 0) center = 0;
            if (center >= n) center = n - 1;

            // The same rule as on a window edge: a big falling lump spreads wider, so a ridge
            // that collapses onto the bottom of the screen raises a broad swell instead of a
            // narrow tower.
            int half = SnowLook.DepositHalfWidth(amount, 4, 24);
            for (int j = -half; j <= half; j++)
            {
                int idx = center + j;
                if (idx < 0 || idx >= n) continue;
                AddGroundMass(idx, amount * SnowLook.DepositKernel(j, half));
            }
        }

        private void AddGroundMass(int index, double add)
        {
            double limit = GroundLimit;
            if (limit <= 0.01 || add <= 0) return;
            double h = SnowHeight[index];
            if (h >= limit) return;
            h += add * EaseFactor(h, limit);
            SnowHeight[index] = Math.Min(h, limit);
        }

        /// <summary>Smooths the ground pile so it forms dunes instead of spikes.</summary>
        private void RelaxGround(int from, int to)
        {
            int n = SnowHeight.Length;
            if (from < 0) from = 0;
            if (to > n) to = n;
            for (int pass = 0; pass < 2; pass++)
            {
                bool changed = false;
                for (int i = from; i < to - 1; i++)
                {
                    double limit = GroundSlope;
                    double w = Math.Max(GroundWet[i], GroundWet[i + 1]);
                    if (w > 0) limit = GroundSlope * (1.0 - WetSlump * Math.Min(1.0, w / 1.5));
                    double diff = SnowHeight[i] - SnowHeight[i + 1];
                    if (diff > limit)
                    {
                        double move = Math.Min((diff - limit) * 0.5, RelaxStepMax);
                        SnowHeight[i] -= move;
                        SnowHeight[i + 1] += move;
                        changed = true;
                    }
                    else if (diff < -limit)
                    {
                        double move = Math.Min((-diff - limit) * 0.5, RelaxStepMax);
                        SnowHeight[i] += move;
                        SnowHeight[i + 1] -= move;
                        changed = true;
                    }
                }
                if (!changed) break;
            }
        }

        /// <summary>
        /// Low-passes the displayed thickness towards the physical one. Physics keeps its own
        /// array, so accumulation and melting stay exact while the picture moves continuously.
        /// The step is rate limited and, more importantly, its change per frame is limited too:
        /// that is what keeps the displayed curve smooth instead of arriving in one visible jump
        /// when a whole clump lands.
        /// </summary>
        private void VisFollow()
        {
            double k = 1.0 - Math.Exp(-SnowLook.FrameDt / SnowLook.VisTau);
            Follow(SnowHeight, GroundVis, GroundVisStep, k);
            for (int i = 0; i < Ledges.Count; i++)
            {
                LedgeView lv = Ledges[i];
                if (lv.Heights == null || lv.Vis == null) continue;
                if (lv.Vis.Length != lv.Heights.Length)
                {
                    lv.Vis = (double[])lv.Heights.Clone();
                    lv.VisStep = new double[lv.Heights.Length];
                }
                if (lv.VisStep == null || lv.VisStep.Length != lv.Heights.Length)
                {
                    lv.VisStep = new double[lv.Heights.Length];
                }
                Follow(lv.Heights, lv.Vis, lv.VisStep, k);
                BuildDisplay(lv);
            }
        }

        /// <summary>
        /// Builds the curve the user actually sees: the low passed thickness with the rounded
        /// shoulders at both ends. The shoulders are display only - the physical ridge keeps its
        /// wedge, because a convex tail would be flattened again by the angle of repose on the
        /// next frame and the snow would keep leaking off the corner. Landing flakes and clumps
        /// read this array too, so they stop on the surface instead of sinking into it.
        /// </summary>
        public static void BuildDisplay(LedgeView lv)
        {
            double[] h = lv.Vis;
            int n = h == null ? 0 : h.Length;
            if (lv.Display == null || lv.Display.Length != n)
            {
                lv.Display = n > 0 ? new double[n] : new double[0];
            }
            if (n == 0) return;

            double taperL = lv.TaperLeft;
            double taperR = lv.TaperRight;
            if (taperL > 0.01)
            {
                double peakL = 0.0;
                int scan = Math.Min(n, (int)(60.0 / SPACING) + 1);
                for (int i = 0; i < scan; i++) if (h[i] > peakL) peakL = h[i];
                taperL = Math.Min(SnowLook.ShoulderRun(peakL), 0.45 * (n * SPACING));
            }
            if (taperR > 0.01)
            {
                double peakR = 0.0;
                int scan = Math.Min(n, (int)(60.0 / SPACING) + 1);
                for (int i = 0; i < scan; i++) if (h[n - 1 - i] > peakR) peakR = h[n - 1 - i];
                taperR = Math.Min(SnowLook.ShoulderRun(peakR), 0.45 * (n * SPACING));
            }
            int leftBuckets = (int)Math.Ceiling(taperL / SPACING);
            int rightBuckets = (int)Math.Ceiling(taperR / SPACING);
            // The envelope is measured to the middle of the first bucket, so the drawn end would
            // start a few percent above the frame and hang in the air. Re-base it on that first
            // sample: the ridge then meets the corner at exactly zero and keeps its shape.
            double envLeft0 = taperL > 0.01 ? SnowLook.EndEnvelope(0.5 * SPACING, taperL) : 0.0;
            double envRight0 = taperR > 0.01 ? SnowLook.EndEnvelope(0.5 * SPACING, taperR) : 0.0;
            if (envLeft0 > 0.98) envLeft0 = 0.98;
            if (envRight0 > 0.98) envRight0 = 0.98;
            for (int i = 0; i < n; i++)
            {
                double d = h[i];
                if (taperL > 0 && i < leftBuckets)
                {
                    double dist = (n > 1) ? (i + 0.5) * SPACING : 0;
                    double e = SnowLook.EndEnvelope(dist, taperL);
                    d *= Math.Max(0.0, (e - envLeft0) / (1.0 - envLeft0));
                }
                if (taperR > 0 && i >= n - rightBuckets)
                {
                    double dist = (n - 1 - i + 0.5) * SPACING;
                    double e = SnowLook.EndEnvelope(dist, taperR);
                    d *= Math.Max(0.0, (e - envRight0) / (1.0 - envRight0));
                }
                if (d < 0) d = 0;
                lv.Display[i] = d;
            }
        }

        /// <summary>
        /// Height of the visible snow surface on a window edge at <paramref name="x"/> (DIP above
        /// the glass top). Interpolated between buckets, so the landing line follows the drawn
        /// curve exactly instead of stepping per bucket.
        /// </summary>
        public static double LedgeSurfaceHeight(LedgeView lv, double x)
        {
            double[] h = (lv.Display != null && lv.Display.Length >= 2) ? lv.Display : lv.Vis;
            if (h == null || h.Length < 2) return 0;
            double u = (x - lv.Left) / SPACING;
            int n = h.Length;
            if (u <= 0) return h[0];
            if (u >= n - 1) return h[n - 1];
            int i = (int)u;
            double t = u - i;
            double a = h[i];
            double b = h[i + 1];
            return a + (b - a) * t;
        }

        /// <summary>Displayed height of the ground drift at a bucket (DIP).</summary>
        public double GetVis(int index)
        {
            if (GroundVis == null || GroundVis.Length == 0) return GetHeight(index);
            if (index < 0) index = 0;
            if (index >= GroundVis.Length) index = GroundVis.Length - 1;
            return GroundVis[index];
        }

        private static void Follow(double[] heights, double[] vis, double[] step, double k)
        {
            int n = Math.Min(heights.Length, Math.Min(vis.Length, step.Length));
            for (int i = 0; i < n; i++)
            {
                double diff = heights[i] - vis[i];
                if (Math.Abs(diff) > SnowLook.VisSnap)
                {
                    vis[i] = heights[i];
                    step[i] = 0;
                    continue;
                }

                double desired = diff * k;
                if (desired > SnowLook.VisRiseStep) desired = SnowLook.VisRiseStep;
                if (desired < -SnowLook.VisFallStep) desired = -SnowLook.VisFallStep;

                // Rises are smoothed in acceleration so clump landings look continuous; falls
                // are allowed to ramp faster so melting stays responsive.
                double maxAccel = diff > 0 ? SnowLook.VisRiseAccel : SnowLook.VisFallAccel;
                double applied = step[i] + SnowLook.Clamp(desired - step[i], -maxAccel, maxAccel);
                if (diff > 0)
                {
                    if (applied > diff) applied = diff;
                    if (applied < 0) applied = 0;
                }
                else
                {
                    if (applied < diff) applied = diff;
                    if (applied > 0) applied = 0;
                }
                vis[i] += applied;
                step[i] = applied;
            }
        }

        /// <summary>
        /// Snow falls onto a window top edge: it sticks to the drift and a little powder
        /// bounces off.
        /// </summary>
        private void LandOnLedge(Flake f, LedgeView lv, double surfaceY)
        {
            // The window edge collects the same snow as the ground, but it is the part the
            // user actually looks at, so it has to build up into a visible ridge within a few
            // seconds instead of a few minutes. The deposit kernel spreads it over +-2 buckets.
            double amount = f.R * Settings.AccumulationSpeed * 4.0 * 1.6 * AccretionStride;
            LedgeDeposit(lv, f.X, amount);

            for (int p = 0; p < 2; p++)
            {
                Particle part = new Particle();
                part.X = f.X + (Rand() - 0.5) * 8;
                part.Y = surfaceY - Rand() * 3;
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

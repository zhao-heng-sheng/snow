using System;
using System.Collections.Generic;
using System.Drawing;

namespace SnowEffect
{
    /// <summary>
    /// Keeps the snow that sits on the top edges of the windows in sync with what the windows
    /// actually do. Window geometry is polled every frame (DWM extended frame bounds) so the
    /// pile sees the real per-frame velocity instead of an eight-frame displacement; the slower
    /// tracker still owns z-order, occlusion and the "can this window hold snow" decision.
    ///
    /// Every overlay owns one manager, because the snow of a window is stored in the coordinate
    /// system of the screen it is drawn on. A window that spans two monitors with a different
    /// DPI would otherwise mix up two different bucket grids and lose snow on both sides.
    /// </summary>
    public sealed class LedgeManager
    {
        /// <summary>The snow of one window edge plus the movement it has not released yet.</summary>
        public sealed class LedgeState
        {
            public readonly LedgeView View = new LedgeView();

            /// <summary>False until the window has been seen once.</summary>
            public bool Known;

            /// <summary>Set while the window is still on this screen.</summary>
            public bool Seen;
        }

        /// <summary>Upper bound of DWM geometry polls per overlay and frame.</summary>
        public const int MaxPolledWindows = 32;

        private readonly WindowTracker tracker;
        private readonly SnowEngine engine;
        private readonly Rectangle bounds;
        private readonly double scale;
        private readonly Dictionary<IntPtr, LedgeState> ledges = new Dictionary<IntPtr, LedgeState>();
        private readonly List<IntPtr> dead = new List<IntPtr>();
        private readonly List<double> spanScratch = new List<double>();

        public LedgeManager(WindowTracker tracker, SnowEngine engine, Rectangle physicalBounds, double scale)
        {
            this.tracker = tracker;
            this.engine = engine;
            bounds = physicalBounds;
            this.scale = scale < 1 ? 1 : scale;
        }

        /// <summary>The snow piles of this manager, one per window.</summary>
        public Dictionary<IntPtr, LedgeState> Ledges { get { return ledges; } }

        /// <summary>
        /// Brings the tracked window edges into this screen's coordinate space, polls their real
        /// geometry and hands the per-frame movement to the snow physics.
        /// </summary>
        public void Sync()
        {
            if (tracker == null || engine == null) return;

            List<WindowEdge> windows = tracker.Windows;
            List<LedgeView> engineLedges = engine.Ledges;
            engineLedges.Clear();

            // Every state starts unseen: a window that is no longer on the screen has to be
            // recognised as gone, otherwise its pile would hang in the air forever.
            foreach (KeyValuePair<IntPtr, LedgeState> pair in ledges) pair.Value.Seen = false;

            int polled = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                WindowEdge edge = windows[i];
                if (!edge.Collectable) continue;

                int l = edge.Left, t = edge.Top, r = edge.Right, b = edge.Bottom;
                if (polled < MaxPolledWindows && tracker.TryGetBounds(edge.Hwnd, out l, out t, out r, out b))
                {
                    polled++;
                }
                else
                {
                    l = edge.Left;
                    t = edge.Top;
                    r = edge.Right;
                    b = edge.Bottom;
                }

                if (r <= bounds.Left || l >= bounds.Right) continue;
                if (t < bounds.Top || t > bounds.Bottom) continue;

                LedgeState state;
                if (!ledges.TryGetValue(edge.Hwnd, out state))
                {
                    state = new LedgeState();
                    ledges[edge.Hwnd] = state;
                }
                state.Seen = true;

                double left = (Math.Max(l, bounds.Left) - bounds.X) / scale;
                double right = (Math.Min(r, bounds.Right) - bounds.X) / scale;
                double top = (t - bounds.Y) / scale;

                // Rounded shoulders only where the real corner of the window is on screen: an
                // edge that runs off the screen keeps its full height, otherwise the snow would
                // visibly thin out at the border where it actually continues.
                bool cornerLeft = l > bounds.Left + 1;
                bool cornerRight = r < bounds.Right - 1;
                double taper = SnowLook.CornerTaper;
                double taperLeft = cornerLeft ? taper : 0.0;
                double taperRight = cornerRight ? taper : 0.0;

                // The window corner is rounded, so a ridge that reaches the edge hangs over the
                // radius and above the glass: leave the corner clear and start the snow inside.
                SnowLook.InsetCorners(ref left, ref right, cornerLeft, cornerRight);

                if (!state.Known)
                {
                    state.Known = true;
                    state.View.Left = left;
                    state.View.Right = right;
                    state.View.Top = top;
                    state.View.TaperLeft = taperLeft;
                    state.View.TaperRight = taperRight;
                    SnowEngine.EnsureBuckets(state.View, BucketCount(left, right));
                    state.View.Vis = (double[])state.View.Heights.Clone();
                    UpdateSpans(state.View, edge);
                    engineLedges.Add(state.View);
                    continue;
                }

                double oldLeft = state.View.Left;
                double oldTop = state.View.Top;
                bool resized = Math.Abs((right - left) - (state.View.Right - state.View.Left)) > 0.5;
                if (resized)
                {
                    // The window got wider or narrower: the snow keeps its place in the world,
                    // so it slides out of the window and drops off the edge.
                    engine.LedgeReflow(state.View, left, right);
                }
                else
                {
                    state.View.Left = left;
                    state.View.Right = right;
                }

                double dx = resized ? 0.0 : left - oldLeft;
                double dy = top - oldTop;
                state.View.Top = top;
                state.View.TaperLeft = taperLeft;
                state.View.TaperRight = taperRight;

                engine.LedgeSlide(state.View, dx, dy, SnowLook.FrameDt);

                UpdateSpans(state.View, edge);
                engineLedges.Add(state.View);
            }

            // Windows that are gone (closed, minimised or moved to another screen) lose their
            // snow: it falls down instead of hanging in the air.
            dead.Clear();
            foreach (KeyValuePair<IntPtr, LedgeState> pair in ledges)
            {
                if (!pair.Value.Seen) dead.Add(pair.Key);
            }
            for (int i = 0; i < dead.Count; i++)
            {
                IntPtr h = dead[i];
                LedgeState state = ledges[h];
                engine.LedgeDrop(state.View);
                ledges.Remove(h);
            }
        }

        private static int BucketCount(double left, double right)
        {
            int buckets = (int)Math.Ceiling((right - left) / SnowEngine.SPACING) + 1;
            return buckets < 2 ? 2 : buckets;
        }

        /// <summary>
        /// Converts the visible parts of the top edge into this screen's coordinates. Only the
        /// parts that no other window covers may collect snow.
        /// </summary>
        private void UpdateSpans(LedgeView view, WindowEdge edge)
        {
            spanScratch.Clear();
            int[] src = edge.VisibleSpans;
            for (int i = 0; i + 1 < src.Length; i += 2)
            {
                int a = Math.Max(src[i], bounds.Left);
                int b = Math.Min(src[i + 1], bounds.Right);
                if (b <= a) continue;
                // The unsheltered part of the edge is clamped to the ridge itself: the ends are
                // kept clear of the rounded corners (see InsetCorners), and a span that ran on to
                // the frame would paint snow over that gap again.
                double l = (a - bounds.X) / scale;
                double r = (b - bounds.X) / scale;
                if (l < view.Left) l = view.Left;
                if (r > view.Right) r = view.Right;
                if (r - l < 0.5) continue;
                spanScratch.Add(l);
                spanScratch.Add(r);
            }

            int pairs = spanScratch.Count / 2;
            if (view.SpanLeft.Length < pairs)
            {
                view.SpanLeft = new double[pairs];
                view.SpanRight = new double[pairs];
            }
            for (int i = 0; i < pairs; i++)
            {
                view.SpanLeft[i] = spanScratch[i * 2];
                view.SpanRight[i] = spanScratch[i * 2 + 1];
            }
            view.SpanCount = pairs;
        }
    }
}
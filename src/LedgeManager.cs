using System;
using System.Collections.Generic;
using System.Drawing;

namespace SnowEffect
{
    /// <summary>
    /// Keeps the snow that sits on the top edges of the windows in sync with what the windows
    /// actually do: it creates a pile for every new window, keeps the pile in place when the
    /// window is resized, shakes the snow off when the window is dragged and drops it when the
    /// window disappears.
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

            /// <summary>Movement that has not been shaken off yet (DIP).</summary>
            public double AccumDx, AccumDy;

            /// <summary>False until the window has been seen once.</summary>
            public bool Known;

            /// <summary>Set while the window is still on this screen.</summary>
            public bool Seen;
        }

        private readonly WindowTracker tracker;
        private readonly SnowEngine engine;
        private readonly Rectangle bounds;
        private readonly double scale;
        private readonly Dictionary<IntPtr, LedgeState> ledges = new Dictionary<IntPtr, LedgeState>();
        private readonly List<IntPtr> dead = new List<IntPtr>();
        private readonly List<double> spanScratch = new List<double>();
        private int trackerVersion = -1;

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
        /// Brings the tracked window edges into this screen's coordinate space and reacts to
        /// what the windows did since the last refresh.
        /// </summary>
        public void Sync()
        {
            if (tracker == null || engine == null) return;

            bool refreshed = tracker.Version != trackerVersion;
            if (refreshed) trackerVersion = tracker.Version;

            List<WindowEdge> windows = tracker.Windows;
            List<LedgeView> engineLedges = engine.Ledges;
            engineLedges.Clear();

            // Every state starts unseen: a window that is no longer on the screen has to be
            // recognised as gone, otherwise its pile would hang in the air forever.
            foreach (KeyValuePair<IntPtr, LedgeState> pair in ledges) pair.Value.Seen = false;

            for (int i = 0; i < windows.Count; i++)
            {
                WindowEdge edge = windows[i];
                if (!edge.Collectable) continue;
                if (edge.Right <= bounds.Left || edge.Left >= bounds.Right) continue;
                if (edge.Top < bounds.Top || edge.Top > bounds.Bottom) continue;

                LedgeState state;
                if (!ledges.TryGetValue(edge.Hwnd, out state))
                {
                    state = new LedgeState();
                    ledges[edge.Hwnd] = state;
                }
                state.Seen = true;

                double left = (Math.Max(edge.Left, bounds.Left) - bounds.X) / scale;
                double right = (Math.Min(edge.Right, bounds.Right) - bounds.X) / scale;
                double top = (edge.Top - bounds.Y) / scale;

                if (!state.Known)
                {
                    state.Known = true;
                    state.View.Left = left;
                    state.View.Right = right;
                    state.View.Top = top;
                    SnowEngine.EnsureBuckets(state.View, BucketCount(left, right));
                }
                else
                {
                    double dx = left - state.View.Left;
                    double dy = top - state.View.Top;

                    if (Math.Abs((right - left) - (state.View.Right - state.View.Left)) > 0.5)
                    {
                        // The window got wider or narrower: the snow keeps its place in the
                        // world, so it slides out of the window and drops off the edge.
                        engine.LedgeReflow(state.View, left, right);
                    }
                    else
                    {
                        state.View.Left = left;
                        state.View.Right = right;
                    }
                    state.View.Top = top;

                    if (refreshed)
                    {
                        state.AccumDx += dx;
                        state.AccumDy += dy;

                        double travel = Math.Sqrt(state.AccumDx * state.AccumDx + state.AccumDy * state.AccumDy);
                        if (travel > 3.0)
                        {
                            engine.LedgeShed(state.View, state.AccumDx, state.AccumDy);
                            state.AccumDx = 0;
                            state.AccumDy = 0;
                        }
                    }
                }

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
                spanScratch.Add((a - bounds.X) / scale);
                spanScratch.Add((b - bounds.X) / scale);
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

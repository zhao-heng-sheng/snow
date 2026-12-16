using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using SharpDX;
using SharpDX.Direct2D1;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;
using Gdi = System.Drawing;
using DXGI = SharpDX.DXGI;

namespace SnowEffect
{
    /// <summary>把 FestiveWorld 的状态画成一整幅会呼吸的冬夜童话。只使用 D2D 基本图元，零外部图片。</summary>
    public sealed partial class FestiveRenderer : IDisposable
    {
        private readonly GpuContext gpu;
        private readonly FestiveWorld w;
        private readonly D2D1.SolidColorBrush br;
        private readonly Dictionary<ToastNote, ToastSprite> toastCache = new Dictionary<ToastNote, ToastSprite>();
        // Direct2D 的路径几何是 COM 对象。树冠、星星和礼物的轮廓每帧都在动，
        // 但它们的“形状”不变：缓存归一化轮廓，每帧只改变换和颜色，避免 60 帧里反复建几何体。
        private readonly Dictionary<int, D2D1.PathGeometry> starGeos = new Dictionary<int, D2D1.PathGeometry>();
        private readonly Dictionary<string, D2D1.PathGeometry> polyGeos = new Dictionary<string, D2D1.PathGeometry>();
        private D2D1.PathGeometry heartGeo;
        private D2D1.PathGeometry[,] treeGeos;
        private D2D1.Bitmap1 footprintLayer;
        private long footprintLayerStamp = long.MinValue;
        private double footprintLayerTime = double.NaN;
        private int footprintLayerCount = -1;
        private int footprintLayerTop;
        private int footprintLayerWidth;
        private int footprintLayerHeight;
        private bool footprintCacheDisabled;
        private D2D1.Bitmap1 garlandSwagLayer;
        private int garlandSwagWidth = -1;
        private int garlandSwagHeight;
        private bool garlandSwagCacheDisabled;
        // 冷杉的树干、四层树冠、积雪和灯线不随时间变化。长成后烘进各自的小位图，
        // 每帧只贴图；彩灯、星星和礼物仍保持原来的独立动画。摇树、生长期和烘焙
        // 失败时自动走原来的矢量路径，所以动效和降级行为不受影响。
        private sealed class TreeSprite : IDisposable
        {
            public D2D1.Bitmap1 Bitmap;
            public ChristmasTree Source;
            public double Height;
            public int Left, Top, Width, HeightPixels;
            public void Dispose()
            {
                if (Bitmap != null) { try { Bitmap.Dispose(); } catch { } Bitmap = null; }
            }
        }
        private TreeSprite[] treeSprites;
        private bool[] treeSpriteFailed;
        private static readonly bool Perf = Environment.GetEnvironmentVariable("SNOW_PERF") == "1";
        private readonly double[] perfMs = new double[20];
        private int perfFrames;
        private int perfFootprintRebuilds;
        private int perfGarlandRebuilds;
        private const int PerfTotal = 17;
        private const int PerfFootprintRebuild = 18;
        private const int PerfGarlandRebuild = 19;
        private bool textDisabled;

        private static readonly uint[] GiftColors = { 0xF27D7D, 0xF6BD62, 0x6ED0AC, 0x74C6EE, 0xB09AEF, 0xF595B9, 0xF8A868 };
        private static readonly uint[] RibbonColors = { 0xFFF3D6, 0xFFF7E8, 0xFDF1D7, 0xFFF8E8, 0xFAF2FF, 0xFFF4F8, 0xFFF3E4 };
        private static readonly uint[] DarkColors = { 0xC45560, 0xC89132, 0x3E9A7C, 0x4693BC, 0x7E68BD, 0xC9688C, 0xCC7644 };
        private static readonly uint[] LightColors = { 0xFFB1A9, 0xFFDD98, 0xA5EDD1, 0xAEE4FF, 0xD7C8FF, 0xFFC2D9, 0xFFC99A };
        private static readonly uint[] FireColors = { 0xFF8E8E, 0xFFD678, 0xFFF2B0, 0x8CE4C4, 0x8EDBFF, 0xC9AEFF, 0xFFA7D1 };
        private static readonly uint[] ScarfColors = { 0xE85D75, 0x4C9FD9, 0x50B590, 0xF2A54A };
        private static readonly uint[] TreeGreens = { 0x2A7560, 0x31836B, 0x3B9478, 0x4AA589 };
        private static readonly uint[] TreeGreensDark = { 0x1C5A4D, 0x1E6254, 0x236D5C, 0x2B7964 };
        private static readonly double[] TreeWidths = { 0.365, 0.292, 0.218, 0.139 };
        private static readonly double[] TreeTops = { -0.49, -0.705, -0.875, -1.035 };
        private static readonly double[] TreeBottoms = { -0.045, -0.365, -0.60, -0.815 };
        private static readonly uint[] TreeLightColors = { 0xFF9E9A, 0xFFD37D, 0x8BE6C8, 0x92D8FF, 0xC2ABFF, 0xFFE7A8 };

        public FestiveRenderer(GpuContext gpu, FestiveWorld world)
        {
            this.gpu = gpu;
            this.w = world;
            br = gpu.Brush;
            br.Opacity = 1f;
        }

        // ============================================================ fundamental shapes
        private static Color4 C(long rgb, double alpha = 1.0)
        {
            return new Color4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, (float)alpha);
        }

        private void SetColor(Color4 c)
        {
            br.Color = c;
            br.Opacity = 1f;
        }

        private void FillEllipse(D2D1.DeviceContext c, double x, double y, double rx, double ry, Color4 col)
        {
            if (rx <= 0.01 || ry <= 0.01 || col.Alpha <= 0.003f) return;
            SetColor(col);
            c.FillEllipse(new D2D1.Ellipse(new Vector2((float)x, (float)y), (float)rx, (float)ry), br);
        }

        private void StrokeEllipse(D2D1.DeviceContext c, double x, double y, double rx, double ry, double width, Color4 col)
        {
            if (rx <= 0.01 || ry <= 0.01 || col.Alpha <= 0.003f) return;
            SetColor(col);
            c.DrawEllipse(new D2D1.Ellipse(new Vector2((float)x, (float)y), (float)rx, (float)ry), br, (float)width);
        }

        private void RRect(D2D1.DeviceContext c, double x, double y, double width, double height, double radius, Color4 col)
        {
            if (width <= 0.01 || height <= 0.01 || col.Alpha <= 0.003f) return;
            double r = Math.Min(radius, Math.Min(width, height) * 0.5);
            D2D1.RoundedRectangle rr = new D2D1.RoundedRectangle();
            rr.Rect = new RawRectangleF((float)x, (float)y, (float)(x + width), (float)(y + height));
            rr.RadiusX = (float)r;
            rr.RadiusY = (float)r;
            SetColor(col);
            c.FillRoundedRectangle(rr, br);
        }

        private void StrokeRRect(D2D1.DeviceContext c, double x, double y, double width, double height, double radius, double stroke, Color4 col)
        {
            if (width <= 0.01 || height <= 0.01 || col.Alpha <= 0.003f) return;
            double r = Math.Min(radius, Math.Min(width, height) * 0.5);
            D2D1.RoundedRectangle rr = new D2D1.RoundedRectangle();
            rr.Rect = new RawRectangleF((float)x, (float)y, (float)(x + width), (float)(y + height));
            rr.RadiusX = (float)r;
            rr.RadiusY = (float)r;
            SetColor(col);
            c.DrawRoundedRectangle(rr, br, (float)stroke);
        }

        private void Line(D2D1.DeviceContext c, double x1, double y1, double x2, double y2, double width, Color4 col)
        {
            if (col.Alpha <= 0.003f) return;
            SetColor(col);
            c.DrawLine(new Vector2((float)x1, (float)y1), new Vector2((float)x2, (float)y2), br, (float)width);
        }

        private void Poly(D2D1.DeviceContext c, Color4 col, params double[] pts)
        {
            if (col.Alpha <= 0.003f || pts == null || pts.Length < 6) return;
            // 固定轮廓（小精灵的蝴蝶结、雪人的胡萝卜鼻子等）只建一次。
            // 坐标量化到 0.05 px 以吸收浮点尾差；真正的每帧变形走下面的专用缓存。
            System.Text.StringBuilder key = new System.Text.StringBuilder(pts.Length * 5);
            for (int i = 0; i < pts.Length; i++) key.Append((long)Math.Round(pts[i] * 20.0)).Append(',');
            string k = key.ToString();
            D2D1.PathGeometry geo;
            if (!polyGeos.TryGetValue(k, out geo))
            {
                geo = BuildPoly(pts);
                if (polyGeos.Count < 512) polyGeos[k] = geo;
            }
            SetColor(col);
            c.FillGeometry(geo, br);
        }

        private D2D1.PathGeometry BuildPoly(double[] pts)
        {
            D2D1.PathGeometry geo = new D2D1.PathGeometry(gpu.D2dFactory);
            using (D2D1.GeometrySink sink = geo.Open())
            {
                sink.BeginFigure(new Vector2((float)pts[0], (float)pts[1]), D2D1.FigureBegin.Filled);
                for (int i = 2; i + 1 < pts.Length; i += 2) sink.AddLine(new Vector2((float)pts[i], (float)pts[i + 1]));
                sink.EndFigure(D2D1.FigureEnd.Closed);
                sink.Close();
            }
            return geo;
        }

        private void Star(D2D1.DeviceContext c, double x, double y, double outer, double inner, int points, double rotation, Color4 col)
        {
            if (col.Alpha <= 0.003f || outer <= 0.01) return;
            int ratioHundredths = Math.Max(1, Math.Min(99, (int)Math.Round(inner / outer * 100.0)));
            int key = points * 1000 + ratioHundredths;
            D2D1.PathGeometry geo;
            if (!starGeos.TryGetValue(key, out geo))
            {
                double ratio = ratioHundredths / 100.0;
                double[] pts = new double[points * 4];
                for (int i = 0; i < points * 2; i++)
                {
                    double a = i * Math.PI / points - Math.PI * 0.5;
                    double rr = (i & 1) == 0 ? 1.0 : ratio;
                    pts[i * 2] = Math.Cos(a) * rr;
                    pts[i * 2 + 1] = Math.Sin(a) * rr;
                }
                geo = BuildPoly(pts);
                starGeos[key] = geo;
            }
            // 单位星形沿径向缩放；非均匀缩放也可让星芒在不同方向轻微拉长。
            RawMatrix3x2 old = SetLocal(c, x, y, outer, outer, rotation);
            SetColor(col);
            c.FillGeometry(geo, br);
            c.Transform = old;
        }

        private void Sparkle(D2D1.DeviceContext c, double x, double y, double r, double rotation, Color4 col)
        {
            if (r <= 0.2 || col.Alpha <= 0.003f) return;
            FillEllipse(c, x, y, r * 2.4, r * 2.4, new Color4(col.Red, col.Green, col.Blue, col.Alpha * 0.15f));
            Star(c, x, y, r, r * 0.20, 4, rotation, col);
            FillEllipse(c, x, y, r * 0.20, r * 0.20, C(0xFFFFFF, col.Alpha * 0.95f));
        }

        private void Heart(D2D1.DeviceContext c, double x, double y, double size, double rotation, Color4 col)
        {
            if (col.Alpha <= 0.003f || size <= 0.01) return;
            if (heartGeo == null)
            {
                double[] pts = new double[40];
                for (int i = 0; i < 20; i++)
                {
                    double t = i / 20.0 * Math.PI * 2.0;
                    pts[i * 2] = 16 * Math.Pow(Math.Sin(t), 3) / 32.0;
                    pts[i * 2 + 1] = -(13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t)) / 32.0;
                }
                heartGeo = BuildPoly(pts);
            }
            RawMatrix3x2 old = SetLocal(c, x, y, size, size, rotation);
            SetColor(col);
            c.FillGeometry(heartGeo, br);
            c.Transform = old;
        }

        private void EnsureTreeGeometries()
        {
            if (treeGeos != null) return;
            // 每层四种归一化轮廓：树冠、左侧柔光、波浪积雪、雪脊亮面。
            // 坐标以树高为 1、树干底为原点；阴影复用树冠几何，仅平移。
            treeGeos = new D2D1.PathGeometry[4, 4];
            const double sx = 0.0;
            for (int tier = 0; tier < 4; tier++)
            {
                double hw = TreeWidths[tier];
                double yT = TreeTops[tier], yB = TreeBottoms[tier], span = yB - yT;
                double tipY = yB, bottomY = yB + span * 0.035, snowY = yT;
                treeGeos[tier, 0] = BuildPoly(new double[] {
                    sx, yT, sx + hw * 0.50, yT + span * 0.42, sx + hw * 1.03, tipY,
                    sx + hw * 0.82, tipY - span * 0.060, sx + hw * 0.63, tipY + span * 0.014,
                    sx + hw * 0.47, tipY - span * 0.058, sx + hw * 0.28, tipY + span * 0.016,
                    sx, bottomY,
                    sx - hw * 0.28, tipY + span * 0.016, sx - hw * 0.47, tipY - span * 0.058,
                    sx - hw * 0.63, tipY + span * 0.014, sx - hw * 0.82, tipY - span * 0.060,
                    sx - hw * 1.03, tipY, sx - hw * 0.50, yT + span * 0.42
                });
                treeGeos[tier, 1] = BuildPoly(new double[] {
                    sx, yT + span * 0.03, sx - hw * 0.48, yT + span * 0.44, sx - hw * 0.96, tipY - span * 0.05,
                    sx - hw * 0.68, tipY - span * 0.10, sx - hw * 0.36, tipY - span * 0.065, sx, bottomY - span * 0.12
                });
                treeGeos[tier, 2] = BuildPoly(new double[] {
                    sx, snowY,
                    sx + hw * 0.50, yT + span * 0.42,
                    sx + hw * 0.985, yB - span * 0.025,
                    sx + hw * 0.89, yB - span * 0.105,
                    sx + hw * 0.78, yB - span * 0.085,
                    sx + hw * 0.68, yB - span * 0.175,
                    sx + hw * 0.57, yB - span * 0.14,
                    sx + hw * 0.45, yB - span * 0.25,
                    sx + hw * 0.34, yB - span * 0.215,
                    sx + hw * 0.225, yB - span * 0.33,
                    sx + hw * 0.11, yB - span * 0.295,
                    sx, yB - span * 0.385,
                    sx - hw * 0.11, yB - span * 0.295,
                    sx - hw * 0.225, yB - span * 0.33,
                    sx - hw * 0.34, yB - span * 0.215,
                    sx - hw * 0.45, yB - span * 0.25,
                    sx - hw * 0.57, yB - span * 0.14,
                    sx - hw * 0.68, yB - span * 0.175,
                    sx - hw * 0.78, yB - span * 0.085,
                    sx - hw * 0.89, yB - span * 0.105,
                    sx - hw * 0.985, yB - span * 0.025,
                    sx - hw * 0.50, yT + span * 0.42
                });
                treeGeos[tier, 3] = BuildPoly(new double[] {
                    sx, snowY, sx + hw * 0.40, yT + span * 0.39, sx + hw * 0.23, yT + span * 0.58,
                    sx + hw * 0.05, yT + span * 0.70, sx - hw * 0.09, yT + span * 0.60, sx - hw * 0.27, yT + span * 0.42
                });
            }
        }

        private RawMatrix3x2 SetLocal(D2D1.DeviceContext c, double px, double py, double sx, double sy, double rot)
        {
            RawMatrix3x2 old = c.Transform;
            Matrix3x2 m = Matrix3x2.Rotation((float)rot) * Matrix3x2.Scaling((float)sx, (float)sy) * Matrix3x2.Translation((float)px, (float)py);
            c.Transform = new RawMatrix3x2(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);
            return old;
        }

        // ============================================================ main draw
        public void Draw(D2D1.DeviceContext c)
        {
            if (w == null || w.Settings == null || !w.Settings.Enabled) return;
            RawMatrix3x2 saved = c.Transform;
            c.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
            try
            {
                if (w.CabinScreenSaverActive)
                {
                    DrawCabinScreenSaver(c);
                    return;
                }
                long p0 = Perf ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                if (w.Settings.AuroraEnabled) DrawAurora(c);
                PerfAdd(0, p0);
                DrawFootprints(c);
                PerfAdd(1, p0);
                DrawLadders(c);
                PerfAdd(2, p0);
                DrawTrees(c, 1);
                PerfAdd(3, p0);
                DrawTrees(c, 0);
                PerfAdd(4, p0);
                if (w.Settings.GarlandsEnabled) DrawBulbs(c);
                PerfAdd(5, p0);
                DrawDroppedGifts(c);
                PerfAdd(6, p0);
                DrawSnowmen(c);
                PerfAdd(7, p0);
                DrawBuddies(c);
                PerfAdd(8, p0);
                DrawCannons(c);
                PerfAdd(9, p0);
                DrawBalls(c);
                PerfAdd(10, p0);
                DrawShots(c);
                PerfAdd(11, p0);
                DrawSleigh(c);
                PerfAdd(12, p0);
                DrawMeteors(c);
                PerfAdd(13, p0);
                DrawFireworks(c);
                PerfAdd(14, p0);
                DrawParticles(c);
                PerfAdd(15, p0);
                DrawToasts(c);
                PerfAdd(16, p0);
                PerfAdd(PerfTotal, p0);
                if (Perf)
                {
                    perfFrames++;
                    if (perfFrames >= 600)
                    {
                        DebugLog.WriteAlways("perf " + w.Width + "x" + w.Height + " draws=" + perfFrames +
                            " fpRebuild=" + perfFootprintRebuilds + "(" + (perfMs[PerfFootprintRebuild] / perfFootprintRebuilds).ToString("F2") + "ms)" +
                            " garlandRebuild=" + perfGarlandRebuilds + "(" + (perfMs[PerfGarlandRebuild] / perfGarlandRebuilds).ToString("F2") + "ms)" +
                            " aurora=" + (perfMs[0] / perfFrames).ToString("F2") +
                            " fp=" + (perfMs[1] / perfFrames).ToString("F2") +
                            " ladder=" + (perfMs[2] / perfFrames).ToString("F2") +
                            " backTrees=" + (perfMs[3] / perfFrames).ToString("F2") +
                            " mainTrees=" + (perfMs[4] / perfFrames).ToString("F2") +
                            " bulbs=" + (perfMs[5] / perfFrames).ToString("F2") +
                            " gifts=" + (perfMs[6] / perfFrames).ToString("F2") +
                            " snowmen=" + (perfMs[7] / perfFrames).ToString("F2") +
                            " buddies=" + (perfMs[8] / perfFrames).ToString("F2") +
                            " cannons=" + (perfMs[9] / perfFrames).ToString("F2") +
                            " balls=" + (perfMs[10] / perfFrames).ToString("F2") +
                            " shots=" + (perfMs[11] / perfFrames).ToString("F2") +
                            " sleigh=" + (perfMs[12] / perfFrames).ToString("F2") +
                            " meteors=" + (perfMs[13] / perfFrames).ToString("F2") +
                            " fireworks=" + (perfMs[14] / perfFrames).ToString("F2") +
                            " particles=" + (perfMs[15] / perfFrames).ToString("F2") +
                            " toasts=" + (perfMs[16] / perfFrames).ToString("F2") +
                            " total=" + (perfMs[PerfTotal] / perfFrames).ToString("F2"));
                        Array.Clear(perfMs, 0, perfMs.Length);
                        perfFrames = 0; perfFootprintRebuilds = 0; perfGarlandRebuilds = 0;
                    }
                }
            }
            finally
            {
                c.Transform = saved;
                br.Opacity = 1f;
                br.Color = new Color4(GpuContext.SnowColorR, GpuContext.SnowColorG, GpuContext.SnowColorB, 1f);
            }
        }

        private void PerfAdd(int stage, long start)
        {
            if (!Perf) return;
            perfMs[stage] += (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        // ============================================================ aurora, stars, meteors
        private void DrawAurora(D2D1.DeviceContext c)
        {
            double t = w.Time;
            uint[] cols = { 0x6CE5C2, 0x79D6FF, 0xA89BFF, 0x71E4D0 };
            for (int ribbon = 0; ribbon < 4; ribbon++)
            {
                double baseY = w.Height * (0.06 + ribbon * 0.034);
                double speed = 0.13 + ribbon * 0.035;
                double length = w.Width / 11.0;
                for (int i = 0; i < 12; i++)
                {
                    double x = w.Width * (i / 11.0) + Math.Sin(t * speed + ribbon * 1.7) * w.Width * 0.045;
                    double wave = Math.Sin(t * (0.28 + ribbon * 0.045) + i * 0.64 + ribbon * 1.9);
                    double y = baseY + wave * w.Height * 0.032 + Math.Sin(i * 1.1 + ribbon) * 12;
                    double a = 0.021 + 0.013 * (0.5 + 0.5 * Math.Sin(t * 0.31 + i * 0.5 + ribbon * 2.1));
                    // 极光带：竖直光帘 + 横向柔光，只有很淡的一层颜色，不抢桌面正文。
                    FillEllipse(c, x, y, length * 0.72, 20 + 11 * Math.Sin(i * 0.8 + ribbon), C(cols[ribbon], (float)a));
                    FillEllipse(c, x + length * 0.18, y - 11, length * 0.22, 50 + 18 * Math.Sin(t * 0.4 + i), C(cols[(ribbon + 1) % 4], (float)(a * 0.75)));
                    FillEllipse(c, x, y + 10, length * 0.6, 15, C(0xD2FFF2, (float)(a * 0.6)));
                }
            }
            for (int i = 0; i < 22; i++)
            {
                double seed = i * 12.9898 + 4.1;
                double sx = (Math.Sin(seed * 3.17) * 0.5 + 0.5) * w.Width;
                double sy = (Math.Sin(seed * 7.31 + 0.7) * 0.5 + 0.5) * w.Height * 0.38 + 6;
                double tw = 0.5 + 0.5 * Math.Sin(t * (1.15 + i * 0.071) + seed * 2.0);
                if (tw < 0.35) continue;
                double r = 0.9 + (Math.Sin(seed * 9.1) * 0.5 + 0.5) * 1.5;
                Sparkle(c, sx, sy, r * (0.7 + tw * 0.5), t * 0.1 + i, C(i % 4 == 0 ? 0xFFF2CA : 0xE7F6FF, (float)(0.48 * tw)));
            }
        }

        private void DrawMeteors(D2D1.DeviceContext c)
        {
            for (int i = 0; i < w.Meteors.Count; i++)
            {
                WishingStar s = w.Meteors[i];
                double lifeT = s.Life > 0 ? s.Age / s.Life : 1;
                double fade = Math.Sin(Math.PI * Math.Min(1, lifeT)) * 0.85 + 0.15;
                double headX = s.X + Math.Sin(w.Time * 2 + s.Phase) * 2;
                double headY = s.Y + Math.Cos(w.Time * 2 + s.Phase) * 2;
                double len = Math.Sqrt(s.VX * s.VX + s.VY * s.VY) * 0.19;
                double ux = s.VX, uy = s.VY;
                double ul = Math.Max(0.001, Math.Sqrt(ux * ux + uy * uy));
                ux /= ul; uy /= ul;
                for (int k = 12; k >= 1; k--)
                {
                    double d = len * k / 12.0;
                    double a = Math.Pow(1 - k / 13.0, 1.9) * 0.42 * fade;
                    double rr = (1 - k / 15.0) * s.Size * 0.95;
                    FillEllipse(c, headX - ux * d, headY - uy * d, rr * 1.2, rr, C(k % 3 == 0 ? 0xFFF2C4 : 0xCFF1FF, (float)a));
                }
                FillEllipse(c, headX, headY, s.Size * 5.5, s.Size * 5.5, C(0xFFE9A8, (float)(0.12 * fade)));
                FillEllipse(c, headX, headY, s.Size * 2.6, s.Size * 2.6, C(0xFFF4D4, (float)(0.30 * fade)));
                Star(c, headX, headY, s.Size * 2.7, s.Size * 0.55, 4, s.Phase + w.Time * 0.5, C(0xFFFEF4, (float)fade));
                FillEllipse(c, headX, headY, s.Size * 0.62, s.Size * 0.62, C(0xFFFFFF, (float)fade));
                // 细碎星尘沿尾迹慢慢散开。
                for (int k = 0; k < 3; k++)
                    Sparkle(c, headX - ux * (len * (0.3 + k * 0.24)) + Math.Sin(s.Phase + k) * 5, headY - uy * (len * (0.3 + k * 0.24)) + k * 3.5,
                        s.Size * (1.1 - k * 0.15), w.Time * 0.6 + k, C(0xFFEDBB, (float)(0.5 * fade)));
            }
        }

        // ============================================================ footprints
        // 成熟的小脚印在 55 秒里几乎静止，只有很慢的淡出。把整条雪地接触带烘成一张
        // 透明位图，每帧只画一次；刚踩下的、正在消散的少数脚印仍逐枚矢量绘制。
        // 这样从最多 660 次椭圆提交降到通常个位数，同时保留淡入淡出和倾斜姿态。
        private D2D1.Bitmap1 UploadGdiBitmap(Gdi.Bitmap bmp, int w, int h)
        {
            Gdi.Imaging.BitmapData data = bmp.LockBits(new Gdi.Rectangle(0, 0, w, h), Gdi.Imaging.ImageLockMode.ReadOnly, Gdi.Imaging.PixelFormat.Format32bppPArgb);
            byte[] bytes = new byte[Math.Abs(data.Stride) * h];
            try { Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); } finally { bmp.UnlockBits(data); }
            D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
            props.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
            props.DpiX = 96; props.DpiY = 96;
            using (DataStream stream = new DataStream(bytes.Length, true, true))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Position = 0;
                return new D2D1.Bitmap1(gpu.Context, new SharpDX.Size2(w, h), stream, Math.Abs(data.Stride), props);
            }
        }

        private void RebuildFootprintLayer()
        {
            long perfStart = Perf ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int top = Math.Max(0, (int)Math.Floor(w.Height - 110));
            int height = Math.Max(1, Math.Min(120, (int)Math.Ceiling(w.Height + 8) - top));
            int width = Math.Max(1, (int)Math.Ceiling(w.Width));
            double now = w.Time;
            D2D1.Bitmap1 next = null;
            using (Gdi.Bitmap bmp = new Gdi.Bitmap(width, height, Gdi.Imaging.PixelFormat.Format32bppPArgb))
            using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
            {
                g.Clear(Gdi.Color.Transparent);
                g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = Gdi.Drawing2D.PixelOffsetMode.HighQuality;
                for (int i = 0; i < w.Footprints.Count; i++)
                {
                    Footprint f = w.Footprints[i];
                    double age = now - f.Born;
                    if (age < 0.15 || age > 55.5) continue;
                    Gdi.Drawing2D.GraphicsState state = g.Save();
                    try
                    {
                        g.TranslateTransform((float)(f.X + (f.Side == 0 ? -2.6 : 2.4)), (float)(f.Y - 1.0 - top));
                        g.RotateTransform((float)(f.Rot * 180.0 / Math.PI));
                        using (Gdi.SolidBrush b1 = new Gdi.SolidBrush(Gdi.Color.FromArgb(98, 0x90, 0xB8, 0xDA)))
                        using (Gdi.SolidBrush b2 = new Gdi.SolidBrush(Gdi.Color.FromArgb(73, 0x78, 0xA6, 0xCD)))
                        using (Gdi.SolidBrush b3 = new Gdi.SolidBrush(Gdi.Color.FromArgb(88, 0xF4, 0xFA, 0xFF)))
                        {
                            g.FillEllipse(b1, -4.0f, -2.0f, 8.0f, 4.0f);
                            g.FillEllipse(b2, -1.9f, -0.9f, 6.0f, 2.8f);
                            g.FillEllipse(b3, -3.0f, -1.2f, 3.6f, 1.4f);
                        }
                    }
                    finally { g.Restore(state); }
                }
                next = UploadGdiBitmap(bmp, width, height);
            }
            if (footprintLayer != null) footprintLayer.Dispose();
            footprintLayer = next;
            footprintLayerTop = top;
            footprintLayerWidth = width;
            footprintLayerHeight = height;
            footprintLayerTime = now;
            if (Perf) { perfFootprintRebuilds++; PerfAdd(PerfFootprintRebuild, perfStart); }
        }

        private void DrawFootprintVector(D2D1.DeviceContext c, Footprint f, double fade)
        {
            double a = 0.48 * fade;
            RawMatrix3x2 old = SetLocal(c, f.X + (f.Side == 0 ? -2.6 : 2.4), f.Y - 1.0, 1, 1, f.Rot);
            FillEllipse(c, 0, 0, 4.0, 2.0, C(0x90B8DA, (float)(a * 0.80)));
            FillEllipse(c, 1.1, 0.5, 3.0, 1.4, C(0x78A6CD, (float)(a * 0.60)));
            FillEllipse(c, -1.2, -0.5, 1.8, 0.7, C(0xF4FAFF, (float)(a * 0.72)));
            c.Transform = old;
        }

        private void DrawFootprints(D2D1.DeviceContext c)
        {
            if (!w.Settings.FootprintsEnabled) return;
            if (!footprintCacheDisabled)
            {
                long stamp = (long)w.Time;
                int count = w.Footprints.Count;
                if (count == 0)
                {
                    if (footprintLayer != null) { footprintLayer.Dispose(); footprintLayer = null; }
                    footprintLayerStamp = stamp; footprintLayerCount = 0;
                }
                else if (footprintLayer == null || stamp != footprintLayerStamp || count < footprintLayerCount)
                {
                    try
                    {
                        RebuildFootprintLayer();
                        footprintLayerStamp = stamp; footprintLayerCount = count;
                    }
                    catch (Exception ex)
                    {
                        footprintCacheDisabled = true;
                        if (footprintLayer != null) { footprintLayer.Dispose(); footprintLayer = null; }
                        DebugLog.WriteAlways("festive footprint cache disabled: " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            if (footprintLayer != null)
            {
                c.DrawBitmap(footprintLayer, new RawRectangleF(0, footprintLayerTop, footprintLayerWidth, footprintLayerTop + footprintLayerHeight), 1f, D2D1.BitmapInterpolationMode.Linear);
            }
            for (int i = 0; i < w.Footprints.Count; i++)
            {
                Footprint f = w.Footprints[i];
                double age = w.Time - f.Born;
                double fade = age < 0 ? 0 : Math.Min(1, age / 0.15) * Math.Max(0, Math.Min(1, (70 - age) / 14.0));
                if (fade <= 0.01) continue;
                if (footprintLayer != null && f.Born <= footprintLayerTime)
                {
                    double cachedAge = footprintLayerTime - f.Born;
                    if (cachedAge >= 0.15 && cachedAge <= 55.5) continue;
                }
                DrawFootprintVector(c, f, fade);
            }
        }

        // ============================================================ trees and ornaments
        private void DrawTrees(D2D1.DeviceContext c, int layout)
        {
            for (int i = 0; i < w.Trees.Count; i++)
            {
                ChristmasTree t = w.Trees[i];
                if (t.Layout != layout) continue;
                if (layout == 1) DrawTree(c, t, i);
            }
            if (layout == 0)
            {
                for (int i = 0; i < w.Trees.Count; i++)
                {
                    ChristmasTree t = w.Trees[i];
                    if (t.Layout == 0) DrawTree(c, t, i);
                }
            }
        }

        /// <summary>在切换本帧绘制目标之前调用。只把长成且安静的树烘焙一次；其余帧无操作。</summary>
        public void PrepareTreeCaches()
        {
            if (w == null || w.Settings == null || !w.Settings.Enabled || !w.Settings.TreesEnabled) return;
            int count = w.Trees.Count;
            if (treeSprites == null || treeSprites.Length != count || treeSpriteFailed == null || treeSpriteFailed.Length != count)
            {
                DisposeTreeSprites();
                treeSprites = new TreeSprite[count];
                treeSpriteFailed = new bool[count];
            }
            for (int i = 0; i < count; i++)
            {
                ChristmasTree t = w.Trees[i];
                TreeSprite existing = treeSprites[i];
                if (existing != null && (!ReferenceEquals(existing.Source, t) || Math.Abs(existing.Height - t.Height) > 0.001))
                {
                    existing.Dispose();
                    treeSprites[i] = null;
                    existing = null;
                    treeSpriteFailed[i] = false;
                }
                if (existing != null || treeSpriteFailed[i] || t == null) continue;
                // Growth 封顶为 1；差一丝都会导致贴图与实时树冠错位，所以只在完全长成后烘焙。
                if (t.Growth < 0.99999 || Math.Abs(t.Growth - 1.0) > 0.00001) continue;
                double h = t.Height * t.Growth;
                if (h < 12) continue;
                TreeSprite sprite = null;
                try
                {
                    int left = (int)Math.Floor(-h * 0.42);
                    int right = (int)Math.Ceiling(h * 0.42);
                    int top = (int)Math.Floor(-h * 1.10);
                    int bottom = (int)Math.Ceiling(h * 0.12);
                    int width = right - left;
                    int height = bottom - top;
                    D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
                    props.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
                    props.DpiX = 96; props.DpiY = 96;
                    props.BitmapOptions = D2D1.BitmapOptions.Target;
                    D2D1.Bitmap1 bmp = new D2D1.Bitmap1(gpu.Context, new SharpDX.Size2(width, height), props);
                    sprite = new TreeSprite();
                    sprite.Bitmap = bmp;
                    sprite.Source = t;
                    sprite.Height = h;
                    sprite.Left = left; sprite.Top = top; sprite.Width = width; sprite.HeightPixels = height;
                    gpu.Context.Target = bmp;
                    gpu.Context.BeginDraw();
                    gpu.Context.Clear(null);
                    gpu.Context.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
                    // 精灵坐标系原点在自己的左上角；把树根锚点换算到 (‑left, ‑top)。
                    DrawTreeBase(gpu.Context, t, h, -left, -top, 0);
                    gpu.Context.EndDraw();
                    treeSprites[i] = sprite;
                }
                catch (Exception ex)
                {
                    if (sprite != null) sprite.Dispose();
                    treeSpriteFailed[i] = true;
                    DebugLog.WriteAlways("festive tree sprite cache disabled: " + ex.GetType().Name + " " + ex.Message);
                    try { gpu.Context.Target = null; } catch { }
                }
            }
        }

        private void DisposeTreeSprites()
        {
            if (treeSprites != null)
            {
                for (int i = 0; i < treeSprites.Length; i++) if (treeSprites[i] != null) treeSprites[i].Dispose();
                treeSprites = null;
            }
            treeSpriteFailed = null;
        }

        /// <summary>不随时间变化的部分：根影、树干、四层冷杉与积雪。可画到屏幕，也可画到树精灵。</summary>
        private void DrawTreeBase(D2D1.DeviceContext c, ChristmasTree t, double h, double bx, double by, double sway)
        {
            FillEllipse(c, bx, by + 1, h * 0.25, h * 0.048, C(0x31576A, 0.16f));
            RRect(c, bx - h * 0.046, by - h * 0.17, h * 0.092, h * 0.20, h * 0.022, C(0x6E4A3B));
            RRect(c, bx - h * 0.035, by - h * 0.15, h * 0.025, h * 0.16, h * 0.012, C(0x916652, 0.78f));
            FillEllipse(c, bx - h * 0.055, by + 0.5, h * 0.115, h * 0.036, C(0xE6F4FF, 0.96f));
            FillEllipse(c, bx + h * 0.035, by - 0.5, h * 0.09, h * 0.028, C(0xF8FCFF, 0.98f));

            EnsureTreeGeometries();
            for (int tier = 0; tier < 4; tier++)
            {
                double hw = TreeWidths[tier] * h;
                double yB = TreeBottoms[tier] * h;
                double span = yB - TreeTops[tier] * h;
                double sx = bx + sway * (0.45 + tier * 0.16);
                double tipY = yB;
                RawMatrix3x2 oldT = SetLocal(c, sx + 2.5, by + 4.0, h, h, 0);
                SetColor(C(TreeGreensDark[tier], 0.50f));
                c.FillGeometry(treeGeos[tier, 0], br);
                c.Transform = oldT;
                oldT = SetLocal(c, sx, by, h, h, 0);
                SetColor(C(TreeGreens[tier]));
                c.FillGeometry(treeGeos[tier, 0], br);
                SetColor(C(0x8DD8B8, 0.17f));
                c.FillGeometry(treeGeos[tier, 1], br);
                c.Transform = oldT;
                oldT = SetLocal(c, sx, by + 2.1, h, h, 0);
                SetColor(C(0xAED6EC, 0.45f));
                c.FillGeometry(treeGeos[tier, 2], br);
                c.Transform = oldT;
                oldT = SetLocal(c, sx, by, h, h, 0);
                SetColor(C(tier == 0 ? 0xEFF8FF : 0xF8FCFF, 0.97f));
                c.FillGeometry(treeGeos[tier, 2], br);
                SetColor(C(0xFFFFFF, 0.85f));
                c.FillGeometry(treeGeos[tier, 3], br);
                c.Transform = oldT;
                FillEllipse(c, sx + hw * 0.82, tipY - span * 0.06, hw * 0.10, span * 0.028, C(0xF8FCFF, 0.95f));
                FillEllipse(c, sx - hw * 0.82, tipY - span * 0.06, hw * 0.10, span * 0.028, C(0xF8FCFF, 0.95f));
            }
        }

        private void DrawTree(D2D1.DeviceContext c, ChristmasTree t, int treeIndex)
        {
            double h = t.Height * t.Growth;
            if (h < 12) return;
            double bx = t.BaseX, by = t.BaseY;
            double shake = t.Shake;
            double sway = Math.Sin(w.Time * 19 + t.Phase) * shake * h * 0.035;
            TreeSprite sprite = null;
            if (shake <= 0.004 && treeSprites != null && treeIndex >= 0 && treeIndex < treeSprites.Length)
            {
                TreeSprite candidate = treeSprites[treeIndex];
                if (candidate != null && candidate.Bitmap != null && ReferenceEquals(candidate.Source, t) && Math.Abs(candidate.Height - h) < 0.001)
                    sprite = candidate;
            }
            if (sprite != null)
            {
                float destLeft = (float)(bx + sprite.Left);
                float destTop = (float)(by + sprite.Top);
                c.DrawBitmap(sprite.Bitmap, new RawRectangleF(destLeft, destTop, destLeft + sprite.Width, destTop + sprite.HeightPixels), 1f, D2D1.BitmapInterpolationMode.Linear);
            }
            else
            {
                DrawTreeBase(c, t, h, bx, by, sway);
            }

            // ---------- 四层蓬松的冷杉树冠（底层到顶层）
            for (int tier = 0; tier < 4; tier++)
            {
                double hw = TreeWidths[tier] * h;
                double yT = TreeTops[tier] * h;
                double yB = TreeBottoms[tier] * h;
                double span = yB - yT;
                double sx = bx + sway * (0.45 + tier * 0.16);

                // 挂在树上的细灯串与彩色小灯。
                int n = tier == 0 ? 9 : (tier == 1 ? 8 : (tier == 2 ? 7 : 5));
                double prevX = 0, prevY = 0;
                for (int k = 0; k <= n; k++)
                {
                    double u = (k / (double)n) * 1.58 - 0.79;
                    double lx = sx + u * hw * 0.83;
                    double ly = by + yT + span * (0.59 + 0.075 * Math.Cos(u * 2.4) + 0.045 * Math.Sin(k * 1.75 + t.Phase + tier));
                    if (k > 0 && sprite == null)
                    {
                        // 比雪面和树冠稍微亮一点的细线，是灯串。
                        Line(c, prevX, prevY, lx, ly, Math.Max(0.6, h * 0.0032), C(0x6E5A3F, 0.56f));
                    }
                    prevX = lx; prevY = ly;
                    if (k == 0 || k == n) continue;
                    uint col = TreeLightColors[(k + tier * 2 + ((int)(t.Phase * 3.0) % 4)) % TreeLightColors.Length];
                    double twinkleAmount = Math.Max(0.0, Math.Min(1.0, w.Settings.GarlandTwinkle));
                    double pulse = 0.78 - 0.23 * twinkleAmount + 0.45 * twinkleAmount * Math.Sin(w.Time * 2.5 + k * 1.4 + tier + t.Phase);
                    double rr = h * (tier == 3 ? 0.0068 : 0.0060) * (0.85 + 0.25 * pulse);
                    FillEllipse(c, lx, ly, rr * 3.0, rr * 3.0, C(col, (float)(0.085 + 0.07 * pulse)));
                    FillEllipse(c, lx, ly, rr * 1.65, rr * 1.65, C(col, (float)(0.18 + 0.12 * pulse)));
                    FillEllipse(c, lx, ly, rr, rr, C(col, (float)(0.72 + 0.28 * pulse)));
                    FillEllipse(c, lx - rr * 0.28, ly - rr * 0.30, rr * 0.38, rr * 0.38, C(0xFFFFFF, (float)(0.74 * pulse + 0.12)));
                }
            }

            // ---------- 树顶星星
            double starX = bx + sway * 1.22, starY = by + (-1.035 * h) - h * 0.035;
            double sr = h * 0.070;
            double tw = 0.62 + 0.38 * Math.Sin(w.Time * 2.1 + t.Phase);
            FillEllipse(c, starX, starY, sr * 2.1, sr * 2.1, C(0xFFE8A0, (float)(0.075 + 0.055 * tw)));
            FillEllipse(c, starX, starY, sr * 1.22, sr * 1.22, C(0xFFF1BC, (float)(0.15 + 0.07 * tw)));
            Star(c, starX, starY, sr, sr * 0.46, 5, Math.Sin(w.Time * 1.25 + t.Phase) * 0.08, C(0xFFD35E, 0.98f));
            Star(c, starX - sr * 0.10, starY - sr * 0.12, sr * 0.63, sr * 0.24, 5, -0.12, C(0xFFF2AA, (float)(0.72 + 0.25 * tw)));
            FillEllipse(c, starX - sr * 0.20, starY - sr * 0.23, sr * 0.16, sr * 0.16, C(0xFFFFFF, 0.90f));
            Sparkle(c, starX + sr * 1.4, starY - sr * 0.9, sr * 0.23 * tw, w.Time * 0.4, C(0xFFF6D2, (float)(0.6 * tw)));

            // ---------- 挂着的礼物和已经点亮的小灯
            for (int i = 0; w.Settings.GiftsEnabled && i < t.Gifts.Count; i++)
            {
                TreeGift g = t.Gifts[i];
                double gx, gy;
                w.GiftAnchor(t, g, out gx, out gy);
                double swayG = t.Shake * Math.Sin(w.Time * 15 + g.Id * 0.9 + g.Tier) * 2.4 * g.Scale;
                gx += swayG;
                if (g.Unwrapped)
                {
                    // 拆过的位置留下一颗一直亮着的小星星，方便知道哪些礼物已经拆过。
                    if (g.UnwrapAge > 0.42)
                    {
                        double pa = Math.Min(1.0, (g.UnwrapAge - 0.42) / 0.5);
                        double twk = 0.56 + 0.44 * Math.Sin(w.Time * 3.2 + g.Id * 1.8);
                        double rr = h * 0.030 * g.Scale;
                        FillEllipse(c, gx, gy, rr * 2.1, rr * 2.1, C(0xFFE39A, (float)(0.08 * pa * twk)));
                        Star(c, gx, gy, rr, rr * 0.32, 4, Math.Sin(w.Time * 0.5 + g.Id) * 0.2, C(0xFFEDB0, (float)((0.55 + 0.4 * twk) * pa)));
                        FillEllipse(c, gx, gy, rr * 0.28, rr * 0.28, C(0xFFFFFF, (float)(pa * (0.55 + 0.4 * twk))));
                    }
                    continue;
                }
                double s = g.Scale * Math.Max(0.82, Math.Min(1.28, h / 240.0));
                double stringTop = gy - 19 * s;
                Line(c, gx, stringTop, gx, gy - 7.5 * s, Math.Max(0.7, 1.1 * s), C(0xF4D37E, 0.78f));
                // 细小的光晕，让礼物在雪景里更好找。
                double glow = 0.5 + 0.5 * Math.Sin(w.Time * 1.7 + g.Id);
                FillEllipse(c, gx, gy, 18 * s, 18 * s, C(0xFFE6A6, (float)(0.055 + 0.035 * glow)));
                RawMatrix3x2 old = SetLocal(c, gx, gy, s, s, g.Swing);
                DrawGift(c, g.ColorIndex, 1.0, false, 0);
                c.Transform = old;
            }
        }

        private static double[] Offset(double[] pts, double dx, double dy)
        {
            double[] r = new double[pts.Length];
            for (int i = 0; i + 1 < pts.Length; i += 2) { r[i] = pts[i] + dx; r[i + 1] = pts[i + 1] + dy; }
            return r;
        }

        /// <summary>以 (0,0) 为礼物盒中心绘制，可放在当前本地变换中。</summary>
        private void DrawGift(D2D1.DeviceContext c, int ci, double alpha, bool opened, double openT)
        {
            uint col = GiftColors[((ci % GiftColors.Length) + GiftColors.Length) % GiftColors.Length];
            uint rib = RibbonColors[((ci % RibbonColors.Length) + RibbonColors.Length) % RibbonColors.Length];
            uint dark = DarkColors[((ci % DarkColors.Length) + DarkColors.Length) % DarkColors.Length];
            uint light = LightColors[((ci % LightColors.Length) + LightColors.Length) % LightColors.Length];
            float a = (float)alpha;
            if (opened)
            {
                // 打开的礼物：盖子向上掀起、慢慢淡出，里面的暖光先飘出来。
                double up = Math.Sin(Math.Min(1, openT) * Math.PI * 0.5) * 7.0;
                double lidRot = -0.5 * openT;
                FillEllipse(c, 0, -2, 12, 8, C(0xFFE9A8, (float)(Math.Max(0, 1 - openT) * 0.35)));
                RRect(c, -9, -6, 18, 14, 3, C(dark, a));
                RRect(c, -8, -5.3, 16, 12.5, 2.6, C(col, a));
                RRect(c, -2, -5, 4, 12.5, 1, C(rib, (float)(a * 0.92)));
                RRect(c, -8, 0, 16, 3, 1, C(rib, (float)(a * 0.82)));
                RawMatrix3x2 old = SetLocal(c, -up * 0.35, -9 - up, 1, 1, lidRot);
                RRect(c, -10.5, -2.1, 21, 4.2, 2, C(dark, a));
                RRect(c, -10, -2.4, 20, 3.5, 1.7, C(col, a));
                FillEllipse(c, -3.4, -3.8, 4.1, 2.8, C(rib, a));
                FillEllipse(c, 3.4, -3.8, 4.1, 2.8, C(rib, a));
                FillEllipse(c, 0, -3.4, 2.0, 2.0, C(light, a));
                c.Transform = old;
                return;
            }
            // 盒身
            RRect(c, -9.2, -6.0, 18.4, 15.0, 3.2, C(dark, (float)(a * 0.95)));
            RRect(c, -8.6, -6.0, 17.2, 13.8, 2.8, C(col, a));
            // 斜角高光
            RRect(c, -8.0, -5.4, 15.6, 4.2, 2.2, C(light, (float)(a * 0.55)));
            RRect(c, 4.0, -3.2, 3.3, 10.2, 1.4, C(dark, (float)(a * 0.30)));
            // 丝带十字
            RRect(c, -2.0, -6.0, 4.0, 14.2, 1.2, C(rib, (float)(a * 0.95)));
            RRect(c, -8.8, -0.8, 17.6, 3.6, 1.3, C(rib, (float)(a * 0.94)));
            // 盒盖
            RRect(c, -10.7, -8.4, 21.4, 5.3, 2.4, C(dark, (float)(a * 0.95)));
            RRect(c, -10.3, -8.8, 20.6, 4.6, 2.2, C(col, a));
            RRect(c, -9.6, -8.3, 18.2, 1.3, 0.6, C(light, (float)(a * 0.76)));
            RRect(c, -2.0, -8.8, 4.0, 4.9, 1.2, C(rib, (float)(a * 0.97)));
            // 蝴蝶结两片和中心结
            FillEllipse(c, -3.6, -10.4, 4.3, 2.9, C(rib, a));
            FillEllipse(c, 3.6, -10.4, 4.3, 2.9, C(rib, a));
            StrokeEllipse(c, -3.6, -10.4, 4.0, 2.5, 0.7, C(dark, (float)(a * 0.38)));
            StrokeEllipse(c, 3.6, -10.4, 4.0, 2.5, 0.7, C(dark, (float)(a * 0.38)));
            FillEllipse(c, 0, -9.8, 2.2, 2.1, C(light, a));
            FillEllipse(c, -0.6, -10.4, 0.8, 0.7, C(0xFFFFFF, (float)(a * 0.82)));
            if (!opened)
            {
                // 盒盖右上角一点晶亮的糖霜。
                FillEllipse(c, 7.7, -7.6, 1.4, 0.8, C(0xFFFFFF, (float)(a * 0.74)));
                FillEllipse(c, -7.2, -6.8, 0.8, 0.6, C(0xFFFFFF, (float)(a * 0.60)));
            }
        }

        private void DrawDroppedGifts(D2D1.DeviceContext c)
        {
            if (!w.Settings.GiftsEnabled) return;
            for (int i = 0; i < w.DroppedGifts.Count; i++)
            {
                DroppedGift g = w.DroppedGifts[i];
                if (g.Opened)
                {
                    double tt = Math.Min(1.0, g.OpenAge / 0.78);
                    RawMatrix3x2 oldOpen = SetLocal(c, g.X, g.Y, g.Scale, g.Scale, g.Rot);
                    DrawGift(c, g.ColorIndex, Math.Max(0, 1 - tt * tt), true, tt);
                    c.Transform = oldOpen;
                    continue;
                }
                // 礼物下方雪地上的影子。
                double gy = w.GroundSurfaceY(g.X);
                double height = Math.Max(0, gy - g.Y);
                double sh = Math.Max(0.35, 1 - height / 180.0);
                FillEllipse(c, g.X, gy + 1, 13 * g.Scale * sh, 4.2 * sh, C(0x31576A, (float)(0.16 * (g.Rest ? 1 : 0.6))));
                if (!g.Rest)
                {
                    // 小礼物自己的迷你降落伞。
                    double sway = Math.Sin(w.Time * 2.5 + g.X * 0.03);
                    double px = g.X, py = g.Y - 28 * g.Scale;
                    FillEllipse(c, px, py, 16, 9, C(0xF27D7D, 0.94f));
                    FillEllipse(c, px - 7, py - 1, 6.2, 8.8, C(0xFFE6B4, 0.96f));
                    FillEllipse(c, px + 7, py - 1, 6.2, 8.8, C(0xFFE6B4, 0.96f));
                    FillEllipse(c, px, py, 4.0, 8.3, C(0xFFF8E5, 0.96f));
                    Line(c, px - 13, py + 3, g.X - 6, g.Y - 9, 0.8, C(0x9A7D66, 0.54f));
                    Line(c, px + 13, py + 3, g.X + 6, g.Y - 9, 0.8, C(0x9A7D66, 0.54f));
                    Sparkle(c, px + sway * 3 + 17, py - 8, 1.7, w.Time * 0.5, C(0xFFF0C2, 0.75f));
                }
                else
                {
                    // 落地后的柔和提示光圈，邀请主人来拆。
                    double glow = 0.5 + 0.5 * Math.Sin(w.Time * 2.0 + g.X * 0.05);
                    FillEllipse(c, g.X, g.Y - 1, 23 * g.Scale, 20 * g.Scale, C(0xFFE5A1, (float)(0.07 + 0.055 * glow)));
                    FillEllipse(c, g.X, g.Y - 4, 16 * g.Scale, 13 * g.Scale, C(0xFFF0BC, (float)(0.06 + 0.055 * glow)));
                    // 顶部一层薄雪。
                    FillEllipse(c, g.X + 2, g.Y - 14 * g.Scale, 4.8 * g.Scale, 1.6 * g.Scale, C(0xFFFFFF, 0.86f));
                    if (g.Age > 50) g.Scale = Math.Max(0.4, g.Scale - 0.008f * (float)((g.Age - 50) * 4));
                }
                RawMatrix3x2 old = SetLocal(c, g.X, g.Y, g.Scale, g.Scale, g.Rot);
                DrawGift(c, g.ColorIndex, 1.0, false, 0);
                c.Transform = old;
            }
        }

        // ============================================================ garlands
        // 松枝、灯线和碎雪不随时间动，烘为顶部一条透明带；闪烁、摇摆的灯珠仍逐帧绘制。
        private void DrawGarlandSwagsVector(D2D1.DeviceContext c)
        {
            int swags = w.Width > 900 ? 3 : 2;
            double sw = w.Width / swags;
            for (int s = 0; s < swags; s++)
            {
                double ax = s * sw;
                double sag = 30.0 + (s % 2) * 9.0 + (s == swags - 1 ? -5 : 0);
                double px = ax, py = 12.0;
                for (int k = 1; k <= 36; k++)
                {
                    double u = k / 36.0;
                    double x = ax + sw * u;
                    double y = 12.0 + sag * Math.Sin(Math.PI * u) + Math.Sin(u * Math.PI * 3.0 + s) * 2.5;
                    Line(c, px, py, x, y, 3.6, C(0x25584A, 0.32f));
                    Line(c, px, py, x, y, 1.25, C(0x4C7E68, 0.82f));
                    // 松针小枝：沿绳向两侧探出的短绿线。
                    double dx = x - px, dy = y - py;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len > 0.001)
                    {
                        double nx = -dy / len, ny = dx / len;
                        double side = (k % 2 == 0) ? 1 : -1;
                        double step = 0.75 + 0.35 * Math.Sin(k * 1.3 + s * 2.1);
                        Line(c, x, y, x + nx * side * 4.6 + 1.6, y + ny * side * 4.6 + 3.6, 1.0, C(0x6DA68D, 0.72f));
                        Line(c, x, y, x - nx * side * 3.2 + 0.8, y - ny * side * 3.2 + 2.3 * step + 1.6, 0.9, C(0x7EB49A, 0.55f));
                    }
                    // 松枝上的碎雪。
                    if (k % 5 == 2) FillEllipse(c, x, y - 1.2, 2.2, 1.1, C(0xF4FAFF, 0.88f));
                    px = x; py = y;
                }
            }
        }

        private void BuildGarlandSwagLayer()
        {
            long perfStart = Perf ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            int width = Math.Max(1, (int)Math.Ceiling(w.Width));
            int height = Math.Min(76, Math.Max(48, (int)Math.Ceiling(w.Height)));
            int swags = w.Width > 900 ? 3 : 2;
            double sw = w.Width / swags;
            D2D1.Bitmap1 next = null;
            using (Gdi.Bitmap bmp = new Gdi.Bitmap(width, height, Gdi.Imaging.PixelFormat.Format32bppPArgb))
            using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
            using (Gdi.Pen pShadow = new Gdi.Pen(Gdi.Color.FromArgb(82, 0x25, 0x58, 0x4A), 3.6f))
            using (Gdi.Pen pRope = new Gdi.Pen(Gdi.Color.FromArgb(209, 0x4C, 0x7E, 0x68), 1.25f))
            using (Gdi.Pen pNeedleA = new Gdi.Pen(Gdi.Color.FromArgb(184, 0x6D, 0xA6, 0x8D), 1.0f))
            using (Gdi.Pen pNeedleB = new Gdi.Pen(Gdi.Color.FromArgb(140, 0x7E, 0xB4, 0x9A), 0.9f))
            using (Gdi.SolidBrush snow = new Gdi.SolidBrush(Gdi.Color.FromArgb(224, 0xF4, 0xFA, 0xFF)))
            {
                g.Clear(Gdi.Color.Transparent);
                g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = Gdi.Drawing2D.PixelOffsetMode.HighQuality;
                for (int s = 0; s < swags; s++)
                {
                    double ax = s * sw;
                    double sag = 30.0 + (s % 2) * 9.0 + (s == swags - 1 ? -5 : 0);
                    double px = ax, py = 12.0;
                    for (int k = 1; k <= 36; k++)
                    {
                        double u = k / 36.0;
                        double x = ax + sw * u;
                        double y = 12.0 + sag * Math.Sin(Math.PI * u) + Math.Sin(u * Math.PI * 3.0 + s) * 2.5;
                        g.DrawLine(pShadow, (float)px, (float)py, (float)x, (float)y);
                        g.DrawLine(pRope, (float)px, (float)py, (float)x, (float)y);
                        double dx = x - px, dy = y - py;
                        double len = Math.Sqrt(dx * dx + dy * dy);
                        if (len > 0.001)
                        {
                            double nx = -dy / len, ny = dx / len;
                            double side = (k % 2 == 0) ? 1 : -1;
                            double step = 0.75 + 0.35 * Math.Sin(k * 1.3 + s * 2.1);
                            g.DrawLine(pNeedleA, (float)x, (float)y, (float)(x + nx * side * 4.6 + 1.6), (float)(y + ny * side * 4.6 + 3.6));
                            g.DrawLine(pNeedleB, (float)x, (float)y, (float)(x - nx * side * 3.2 + 0.8), (float)(y - ny * side * 3.2 + 2.3 * step + 1.6));
                        }
                        if (k % 5 == 2) g.FillEllipse(snow, (float)(x - 2.2), (float)(y - 1.2 - 1.1), 4.4f, 2.2f);
                        px = x; py = y;
                    }
                }
                next = UploadGdiBitmap(bmp, width, height);
            }
            if (garlandSwagLayer != null) garlandSwagLayer.Dispose();
            garlandSwagLayer = next;
            garlandSwagWidth = width;
            garlandSwagHeight = height;
            if (Perf) { perfGarlandRebuilds++; PerfAdd(PerfGarlandRebuild, perfStart); }
        }

        private void DrawBulbs(D2D1.DeviceContext c)
        {
            if (w.Bulbs.Count == 0) return;
            if (!garlandSwagCacheDisabled)
            {
                int width = Math.Max(1, (int)Math.Ceiling(w.Width));
                if (garlandSwagLayer == null || garlandSwagWidth != width)
                {
                    try { BuildGarlandSwagLayer(); }
                    catch (Exception ex)
                    {
                        garlandSwagCacheDisabled = true;
                        if (garlandSwagLayer != null) { garlandSwagLayer.Dispose(); garlandSwagLayer = null; }
                        DebugLog.WriteAlways("festive garland swag cache disabled: " + ex.GetType().Name + " " + ex.Message);
                    }
                }
            }
            if (garlandSwagLayer != null)
                c.DrawBitmap(garlandSwagLayer, new RawRectangleF(0, 0, garlandSwagWidth, garlandSwagHeight), 1f, D2D1.BitmapInterpolationMode.Linear);
            else
                DrawGarlandSwagsVector(c);
            // 第二遍画彩灯和光晕，让光晕叠在松枝上。
            uint[][] palettes = {
                new uint[] { 0xFF8484, 0xFFD178, 0x7BE2BE, 0x86D4FF, 0xFF9DCC, 0xC8ACFF },
                new uint[] { 0xFFD16F, 0xFFF1C2, 0xFFB46A, 0xFFE29B, 0xFFF7DE },
                new uint[] { 0x8EE2FF, 0xB6ACFF, 0xC3F6FF, 0x9FDFFF, 0xE2D2FF },
                new uint[] { 0xFF9BC2, 0x9CEBCB, 0xFFF2B5, 0xFFB4D6, 0xA8E8F5, 0xFFFFFF }
            };
            uint[] pal = palettes[Math.Max(0, Math.Min(3, w.Settings.GarlandPreset))];
            double twinkle = Math.Max(0.0, Math.Min(1.0, w.Settings.GarlandTwinkle));
            for (int i = 0; i < w.Bulbs.Count; i++)
            {
                GarlandBulb b = w.Bulbs[i];
                double x = b.X + Math.Sin(w.Time * 1.3 + b.SwayPhase) * 1.3;
                double y = b.Y + 2.3 + Math.Sin(w.Time * 1.7 + b.SwayPhase) * 0.8;
                double tw = 0.78 - 0.20 * twinkle + 0.42 * twinkle * Math.Sin(w.Time * 2.6 + b.TwinklePhase);
                uint col = pal[b.ColorIndex % pal.Length];
                double r = b.Size;
                // 灯头与垂线
                Line(c, b.X, b.Y + 0.5, x, y - r * 0.9, 1.0, C(0xD5B56A, 0.8f));
                RRect(c, x - r * 0.52, y - r * 1.2, r * 1.04, r * 0.82, 0.8, C(0xE8C781, 0.9f));
                // 三层柔光
                FillEllipse(c, x, y, r * 3.9, r * 3.7, C(col, (float)(0.065 + 0.05 * tw)));
                FillEllipse(c, x, y, r * 2.35, r * 2.25, C(col, (float)(0.11 + 0.08 * tw)));
                FillEllipse(c, x, y, r * 1.42, r * 1.40, C(col, (float)(0.27 + 0.12 * tw)));
                FillEllipse(c, x, y, r * 0.98, r * 1.12, C(col, (float)(0.76 + 0.24 * tw)));
                FillEllipse(c, x - r * 0.30, y - r * 0.36, r * 0.32, r * 0.42, C(0xFFFFFF, (float)(0.58 + 0.30 * tw)));
                if (tw > 0.86) Sparkle(c, x + 1, y, r * 0.45, w.Time * 0.2 + i, C(0xFFFEF2, (float)((tw - 0.86) * 5.5)));
            }
        }
    }
}

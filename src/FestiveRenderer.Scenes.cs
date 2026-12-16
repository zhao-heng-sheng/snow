using System;
using SharpDX;
using SharpDX.Direct2D1;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;

namespace SnowEffect
{
    public sealed partial class FestiveRenderer
    {
        // ============================================================ ladders to the tree tops
        private void DrawLadders(D2D1.DeviceContext c)
        {
            if (!w.Settings.BuddiesEnabled) return;
            for (int i = 0; i < w.Buddies.Count; i++)
            {
                SnowBuddy b = w.Buddies[i];
                if (b.State != 7 && b.State != 8 && b.State != 9) continue;
                double topX = b.LadderX;
                double topY = b.LadderTopY;
                double bottomX = topX + b.LadderSide * 17;
                double bottomY = w.GroundSurfaceY(bottomX) + 1;
                double dx = topX - bottomX, dy = topY - bottomY;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 20) continue;
                double ux = dx / len, uy = dy / len;
                double nx = -uy, ny = ux;
                double half = 7.0;
                // 两根糖果条纹的软梯立柱：先画奶油色底，再绕红色斜纹。
                for (int side = -1; side <= 1; side += 2)
                {
                    double ox = nx * side * half, oy = ny * side * half;
                    Line(c, bottomX + ox, bottomY + oy, topX + ox, topY + oy, 3.6, C(0xF3D9B2, 0.94f));
                    int bands = (int)(len / 15);
                    for (int k = 0; k < bands; k++)
                    {
                        double t0 = (k + 0.15) / (double)bands;
                        double t1 = Math.Min(1, (k + 0.66) / (double)bands);
                        Line(c, bottomX + dx * t0 + ox, bottomY + dy * t0 + oy, bottomX + dx * t1 + ox, bottomY + dy * t1 + oy,
                            3.8, C(0xE56A72, 0.92f));
                    }
                }
                int rungs = (int)(len / 10.0);
                for (int k = 1; k < rungs; k++)
                {
                    double t = k / (double)rungs;
                    double cx = bottomX + dx * t, cy = bottomY + dy * t;
                    // 横档：像包着糖霜的小木棍。
                    Line(c, cx - nx * half, cy - ny * half, cx + nx * half, cy + ny * half, 2.3, C(0xFFF4DE, 0.94f));
                    Line(c, cx - nx * half, cy - ny * half + 0.8, cx + nx * half, cy + ny * half + 0.8, 0.9, C(0xD9A16C, 0.65f));
                }
                // 梯顶的蝴蝶结和一小撮松枝。
                FillEllipse(c, topX, topY + 2, 9, 6, C(0x68B799, 0.90f));
                FillEllipse(c, topX - 5, topY + 1, 5.5, 3.8, C(0x8CD2B4, 0.88f));
                FillEllipse(c, topX + 5, topY + 1, 5.5, 3.8, C(0x77C3A5, 0.88f));
                FillEllipse(c, topX - 5.5, topY - 3.2, 5.0, 3.3, C(0xE96570, 0.97f));
                FillEllipse(c, topX + 5.5, topY - 3.2, 5.0, 3.3, C(0xF07C84, 0.97f));
                FillEllipse(c, topX, topY - 2.8, 2.7, 2.6, C(0xFFD67D));
                Sparkle(c, topX + 11, topY + 9, 1.9, w.Time * 0.5, C(0xFFF1BF, 0.76f));
                Sparkle(c, topX - 12, topY + 15, 1.4, w.Time * 0.4 + 1, C(0xFFF1BF, 0.62f));
            }
        }

        // ============================================================ snowmen
        private void DrawSnowmen(D2D1.DeviceContext c)
        {
            if (!w.Settings.SnowballsEnabled) return;
            for (int i = 0; i < w.Snowmen.Count; i++)
            {
                SnowMan s = w.Snowmen[i];
                double r = s.Size;
                double a = Math.Max(0, Math.Min(1, s.Fade));
                if (a < 0.01) continue;
                double hop = Math.Sin(Math.Min(1, s.Hop) * Math.PI) * 9.0;
                double theta = (float)(Math.Sin(w.Time * 20 + s.Phase) * 0.17 * s.Wobble);
                // 地面影子
                FillEllipse(c, s.X, s.BaseY + 1, r * 1.15, r * 0.28, C(0x2F586E, (float)(0.20 * a)));
                RawMatrix3x2 old = SetLocal(c, s.X, s.BaseY - hop, 1, 1, theta);
                DrawSnowmanLocal(c, r, a, s);
                c.Transform = old;
            }
        }

        private void DrawSnowmanLocal(D2D1.DeviceContext c, double r, double a, SnowMan s)
        {
            // ---------- 三团雪：先给冷蓝背光，再叠暖白的主雪团
            FillEllipse(c, r * 0.10, -r * 0.94, r * 1.035, r * 0.98, C(0xB7D8ED, (float)(0.96 * a)));
            FillEllipse(c, -r * 0.035, -r * 0.985, r * 1.0, r * 0.95, C(0xF8FCFF, a));
            StrokeEllipse(c, 0, -r * 0.96, r * 1.04, r * 0.985, Math.Max(0.8, r * 0.025), C(0x8BB4D2, (float)(0.82 * a)));
            FillEllipse(c, -r * 0.38, -r * 1.28, r * 0.33, r * 0.19, C(0xFFFFFF, (float)(0.76 * a)));
            // 小手臂：两根细枝，随 Wobble 轻轻摆动。
            double armWave = Math.Sin(w.Time * 1.8 + s.Phase) * 0.05 * s.Wobble;
            double lx = -r * 0.52, ly = -r * 2.22, lx2 = -r * 1.38, ly2 = -r * 2.52 - r * armWave * 3;
            Line(c, lx, ly, lx2, ly2, Math.Max(1.4, r * 0.072), C(0x74503F, (float)(0.96 * a)));
            Line(c, lx2, ly2, lx2 - r * 0.19, ly2 - r * 0.14, Math.Max(1.1, r * 0.055), C(0x74503F, (float)(0.96 * a)));
            Line(c, lx2 + r * 0.04, ly2 + r * 0.006, lx2 - r * 0.10, ly2 - r * 0.22, Math.Max(1.1, r * 0.055), C(0x74503F, (float)(0.96 * a)));
            double rx = r * 0.52, ry = -r * 2.22, rx2 = r * 1.36, ry2 = -r * 2.55 + r * armWave * 3;
            Line(c, rx, ry, rx2, ry2, Math.Max(1.4, r * 0.072), C(0x74503F, (float)(0.96 * a)));
            Line(c, rx2, ry2, rx2 + r * 0.20, ry2 - r * 0.12, Math.Max(1.1, r * 0.055), C(0x74503F, (float)(0.96 * a)));
            Line(c, rx2 - r * 0.03, ry2, rx2 + r * 0.08, ry2 - r * 0.22, Math.Max(1.1, r * 0.055), C(0x74503F, (float)(0.96 * a)));
            // 树莓一样的雪球小手套
            FillEllipse(c, lx2 - r * 0.19, ly2 - r * 0.14, r * 0.06, r * 0.06, C(0xF57078, a));

            FillEllipse(c, r * 0.075, -r * 2.21, r * 0.72, r * 0.69, C(0xB7D8ED, (float)(0.95 * a)));
            FillEllipse(c, -r * 0.025, -r * 2.255, r * 0.70, r * 0.665, C(0xF9FDFF, a));
            StrokeEllipse(c, 0, -r * 2.25, r * 0.74, r * 0.70, Math.Max(0.7, r * 0.021), C(0x8BB4D2, (float)(0.78 * a)));
            FillEllipse(c, -r * 0.28, -r * 2.48, r * 0.22, r * 0.13, C(0xFFFFFF, (float)(0.72 * a)));

            FillEllipse(c, r * 0.055, -r * 3.16, r * 0.515, r * 0.49, C(0xB7D8ED, (float)(0.95 * a)));
            FillEllipse(c, -r * 0.02, -r * 3.20, r * 0.505, r * 0.485, C(0xFCFEFF, a));
            StrokeEllipse(c, 0, -r * 3.18, r * 0.52, r * 0.49, Math.Max(0.7, r * 0.021), C(0x8BB4D2, (float)(0.78 * a)));
            FillEllipse(c, -r * 0.19, -r * 3.40, r * 0.18, r * 0.11, C(0xFFFFFF, (float)(0.78 * a)));

            // 腮红、煤球眼睛和小纽扣。
            FillEllipse(c, -r * 0.30, -r * 3.13, r * 0.105, r * 0.06, C(0xFF9AA5, (float)(0.42 * a)));
            FillEllipse(c, r * 0.31, -r * 3.13, r * 0.105, r * 0.06, C(0xFF9AA5, (float)(0.42 * a)));
            double blink = Math.Sin(w.Time * 1.5 + s.Phase) > 0.965 ? 0.22 : 1.0;
            FillEllipse(c, -r * 0.18, -r * 3.265, r * 0.064, r * 0.072 * blink, C(0x35424F, a));
            FillEllipse(c, r * 0.18, -r * 3.265, r * 0.064, r * 0.072 * blink, C(0x35424F, a));
            if (blink > 0.5)
            {
                FillEllipse(c, -r * 0.20, -r * 3.29, r * 0.023, r * 0.023, C(0xFFFFFF, (float)(0.9 * a)));
                FillEllipse(c, r * 0.16, -r * 3.29, r * 0.023, r * 0.023, C(0xFFFFFF, (float)(0.9 * a)));
            }
            // 胡萝卜鼻子：向右微翘，顶部有一小道高光。
            Poly(c, C(0xF39545, (float)a), -r * 0.015, -r * 3.195, r * 0.60, -r * 3.12, -r * 0.02, -r * 3.075);
            Poly(c, C(0xFFB766, (float)(0.9 * a)), -r * 0.005, -r * 3.175, r * 0.34, -r * 3.14, -r * 0.005, -r * 3.13);
            // 煤球微笑
            for (int k = -2; k <= 2; k++)
            {
                double u = k / 2.0;
                FillEllipse(c, r * 0.015 + u * r * 0.23, -r * 3.075 + r * 0.085 * (1 - u * u), r * 0.034, r * 0.034, C(0x46515D, (float)(0.90 * a)));
            }
            FillEllipse(c, r * 0.005, -r * 1.98, r * 0.085, r * 0.085, C(0x3B4652, a));
            FillEllipse(c, r * 0.01, -r * 1.70, r * 0.075, r * 0.075, C(0x3B4652, a));
            FillEllipse(c, r * 0.01, -r * 1.44, r * 0.065, r * 0.065, C(0x3B4652, a));
            FillEllipse(c, -r * 0.018, -r * 2.00, r * 0.025, r * 0.025, C(0xFFFFFF, (float)(0.50 * a)));

            // 围巾：一圈暖色毛线，加一条垂下来的围巾尾巴。
            uint sc = ScarfColors[Math.Abs(s.ScarfIndex) % ScarfColors.Length];
            uint scLight = LightColors[(Math.Abs(s.ScarfIndex) + 2) % LightColors.Length];
            RRect(c, r * 0.15, -r * 2.60, r * 0.20, r * 0.78, r * 0.08, C(sc, (float)(0.94 * a)));
            RRect(c, r * 0.15, -r * 2.14, r * 0.20, r * 0.065, r * 0.03, C(scLight, (float)(0.92 * a)));
            RRect(c, r * 0.15, -r * 2.46, r * 0.20, r * 0.065, r * 0.03, C(scLight, (float)(0.95 * a)));
            RRect(c, r * 0.15, -r * 1.88, r * 0.20, r * 0.06, r * 0.03, C(scLight, (float)(0.92 * a)));
            RRect(c, -r * 0.550, -r * 2.69, r * 1.10, r * 0.225, r * 0.11, C(sc, (float)(0.98 * a)));
            RRect(c, -r * 0.52, -r * 2.655, r * 1.04, r * 0.065, r * 0.03, C(scLight, (float)(0.94 * a)));
            RRect(c, -r * 0.40, -r * 2.54, r * 0.80, r * 0.04, r * 0.02, C(0xFFFFFF, (float)(0.30 * a)));
            // 小绒球流苏
            FillEllipse(c, r * 0.25, -r * 1.81, r * 0.085, r * 0.085, C(scLight, (float)(0.95 * a)));

            if (s.TipHat)
            {
                // 红彤彤的圣诞帽，尖尖向右垂下来，带白绒球。
                double tipSway = Math.Sin(w.Time * 1.8 + s.Phase + 0.6) * r * 0.045;
                Poly(c, C(0xE8515F, (float)a),
                    -r * 0.43, -r * 3.70, -r * 0.39, -r * 3.92, -r * 0.10, -r * 4.09,
                    r * 0.20, -r * 4.12, r * 0.50, -r * 4.24 + tipSway, r * 0.48, -r * 4.36 + tipSway,
                    r * 0.36, -r * 4.03, r * 0.43, -r * 3.70);
                Poly(c, C(0xFF7380, (float)(0.62 * a)), -r * 0.29, -r * 3.73, -r * 0.27, -r * 3.90, -r * 0.06, -r * 4.02, r * 0.02, -r * 3.73);
                FillEllipse(c, r * 0.51, -r * 4.30 + tipSway, r * 0.135, r * 0.135, C(0xFFFDF7, a));
                FillEllipse(c, r * 0.55, -r * 4.34 + tipSway, r * 0.045, r * 0.045, C(0xFFFFFF, (float)(0.9 * a)));
                RRect(c, -r * 0.53, -r * 3.79, r * 1.06, r * 0.22, r * 0.11, C(0xFFFCF5, a));
                RRect(c, -r * 0.46, -r * 3.75, r * 0.92, r * 0.06, r * 0.03, C(0xFFFFFF, (float)(0.85 * a)));
            }
            else
            {
                // 另一种打扮：毛茸茸的青绿色绒线帽。
                long hat = s.ScarfIndex % 2 == 0 ? 0x4E9FCA : 0x47AD8E;
                FillEllipse(c, 0, -r * 3.83, r * 0.44, r * 0.31, C(hat, (float)a));
                FillEllipse(c, -r * 0.13, -r * 3.93, r * 0.21, r * 0.09, C(0xA8DCF1, (float)(0.55 * a)));
                RRect(c, -r * 0.50, -r * 3.78, r * 1.0, r * 0.21, r * 0.10, C(0xFFFDF7, a));
                RRect(c, -r * 0.43, -r * 3.745, r * 0.86, r * 0.06, r * 0.03, C(0xFFFFFF, (float)(0.88 * a)));
                FillEllipse(c, 0, -r * 4.18, r * 0.16, r * 0.15, C(0xFFFBF2, a));
                FillEllipse(c, -r * 0.05, -r * 4.22, r * 0.055, r * 0.05, C(0xFFFFFF, (float)(0.9 * a)));
            }
            if (s.Hop > 0.05)
            {
                // 被点了一下：周围冒出一圈开心的小星。
                double hw = s.Hop;
                Sparkle(c, -r * 1.05, -r * 3.3, r * 0.16 * hw, w.Time * 0.4, C(0xFFF0B5, (float)(0.8 * a * hw)));
                Sparkle(c, r * 1.10, -r * 2.95, r * 0.13 * hw, 0.3, C(0xFFF8DC, (float)(0.75 * a * hw)));
                Sparkle(c, r * 0.72, -r * 4.15, r * 0.12 * hw, 0.1, C(0xFFD0D7, (float)(0.8 * a * hw)));
            }
        }

        // ============================================================ snowballs
        private void DrawBalls(D2D1.DeviceContext c)
        {
            if (!w.Settings.SnowballsEnabled) return;
            for (int i = 0; i < w.Balls.Count; i++)
            {
                SnowBall b = w.Balls[i];
                double r = Math.Max(1, b.R);
                if (!b.Held || b.Grounded)
                {
                    double surf = w.GroundSurfaceY(b.X);
                    double dist = Math.Max(0, surf - (b.Y + r));
                    double sh = Math.Max(0.30, 1 - dist / 280.0);
                    FillEllipse(c, b.X + 2, surf + 1.5, r * 1.02 * sh, r * 0.28 * sh, C(0x264C63, (float)(0.20 * sh)));
                }
                if (b.GrowFlash > 0.02)
                {
                    double gf = b.GrowFlash;
                    FillEllipse(c, b.X, b.Y, r * (1.45 + gf * 0.28), r * (1.45 + gf * 0.28), C(0xD8F1FF, (float)(0.15 * gf)));
                    StrokeEllipse(c, b.X, b.Y, r * 1.24, r * 1.24, 1.2, C(0xFFFFFF, (float)(0.42 * gf)));
                }
                RawMatrix3x2 old = SetLocal(c, b.X, b.Y, 1, 1, b.Angle);
                // 冷蓝背光，右下暗部
                FillEllipse(c, r * 0.105, r * 0.115, r * 0.985, r * 0.965, C(0xB9D8EE, 1f));
                FillEllipse(c, -r * 0.035, -r * 0.04, r * 0.95, r * 0.94, C(0xF6FBFF, 1f));
                // 顶上受光的高光
                FillEllipse(c, -r * 0.33, -r * 0.39, r * 0.35, r * 0.24, C(0xFFFFFF, 0.80f));
                FillEllipse(c, -r * 0.44, -r * 0.48, r * 0.12, r * 0.085, C(0xFFFFFF, 0.95f));
                // 像棉花糖一样的雪粒凹痕，随滚动一起旋转。
                for (int k = 0; k < 7; k++)
                {
                    double ang = b.Seed + k * 2.399963;
                    double rad = r * (0.30 + 0.42 * ((k * 37 % 11) / 10.0));
                    double dx = Math.Cos(ang) * rad, dy = Math.Sin(ang) * rad;
                    FillEllipse(c, dx, dy, r * 0.075, r * 0.055, C(0xA7CCE5, 0.32f));
                    FillEllipse(c, dx - r * 0.025, dy + r * 0.015, r * 0.038, r * 0.03, C(0xFFFFFF, 0.42f));
                }
                StrokeEllipse(c, 0, 0, r, r, Math.Max(0.8, r * 0.042), C(0x9CC3DF, 0.86f));
                c.Transform = old;
                if (b.GrowFlash > 0.12)
                {
                    Sparkle(c, b.X - r * 0.75, b.Y - r * 0.8, r * 0.25 * b.GrowFlash + 1.3, 0.4, C(0xFFFFFF, (float)(0.74 * b.GrowFlash)));
                    Sparkle(c, b.X + r * 0.9, b.Y - r * 0.1, r * 0.16 * b.GrowFlash + 1.0, 0.2, C(0xFFF0CF, (float)(0.65 * b.GrowFlash)));
                }
            }
        }

        // ============================================================ toy snowball cannons
        private void DrawCannons(D2D1.DeviceContext c)
        {
            if (!w.Settings.SnowballsEnabled) return;
            uint[] body = { 0xE15A64, 0x3FAE9B, 0xE6A43F, 0x917EDD };
            uint[] trim = { 0xF9D17C, 0xFFEAB5, 0xFFF0C0, 0xE4D6FF };
            for (int i = 0; i < w.Cannons.Count; i++)
            {
                ToyCannon cn = w.Cannons[i];
                double scale = cn.Scale;
                uint col = body[Math.Abs(cn.Style) % body.Length];
                uint gold = trim[Math.Abs(cn.Style) % trim.Length];
                FillEllipse(c, cn.X, cn.Y + 1.5, 22 * scale, 5 * scale, C(0x254B62, 0.18f));
                // ---- 小轮子与车架
                RawMatrix3x2 old = SetLocal(c, cn.X, cn.Y, cn.Facing * scale, scale, 0);
                for (int wi = 0; wi < 2; wi++)
                {
                    double wx = wi == 0 ? -8.5 : 9.5, wy = -8.0, wr = wi == 0 ? 8.0 : 7.0;
                    FillEllipse(c, wx, wy, wr, wr, C(0x523B36));
                    FillEllipse(c, wx, wy, wr * 0.78, wr * 0.78, C(col));
                    FillEllipse(c, wx, wy, wr * 0.34, wr * 0.34, C(gold));
                    for (int sp = 0; sp < 4; sp++)
                    {
                        double a = cn.WheelAngle + sp * Math.PI / 4.0;
                        Line(c, wx + Math.Cos(a) * wr * 0.38, wy + Math.Sin(a) * wr * 0.38,
                            wx + Math.Cos(a) * wr * 0.72, wy + Math.Sin(a) * wr * 0.72, 1.25, C(0xFFF1D4, 0.9f));
                    }
                    FillEllipse(c, wx, wy, wr * 0.14, wr * 0.14, C(0x6B4B3E));
                }
                RRect(c, -12, -16, 24, 9, 4, C(0x67473D));
                RRect(c, -10.5, -16.5, 21, 6, 3, C(col));
                RRect(c, -8, -15.7, 16, 1.2, 0.6, C(0xFFD9CC, 0.5f));
                c.Transform = old;

                // ---- 炮管：以耳轴为中心，按照 c.Angle 上扬；发射时向后一顿。
                double pvx = cn.X - cn.Facing * 4.5 * cn.Recoil * scale;
                double pvy = cn.Y - 17.5 * scale;
                double len = 25.0 * scale;
                double angle = cn.Angle;
                double ex = pvx + cn.Facing * Math.Cos(angle) * len;
                double ey = pvy + Math.Sin(angle) * len;
                double nx = pvx + cn.Facing * Math.Cos(angle) * len * 0.45;
                double ny = pvy + Math.Sin(angle) * len * 0.45;
                Line(c, pvx, pvy, ex, ey, 13.0 * scale, C(0x4D3832, 0.92f));
                Line(c, pvx, pvy, ex, ey, 10.2 * scale, C(col));
                Line(c, pvx, pvy - 2.4 * scale, ex, ey - 2.4 * scale, 3.0 * scale, C(0xFFB5B5, 0.38f));
                FillEllipse(c, pvx, pvy, 6.3 * scale, 6.3 * scale, C(col));
                FillEllipse(c, pvx, pvy, 2.5 * scale, 2.5 * scale, C(gold));
                // 炮口金边和深色内膛
                FillEllipse(c, ex, ey, 7.0 * scale, 7.0 * scale, C(0x4D3832, 0.98f));
                FillEllipse(c, ex, ey, 6.0 * scale, 6.0 * scale, C(gold));
                double ix = ex + cn.Facing * Math.Cos(angle) * 1.4 * scale;
                double iy = ey + Math.Sin(angle) * 1.4 * scale;
                FillEllipse(c, ix, iy, 3.8 * scale, 3.8 * scale, C(0x3B2D2D));
                // 炮管上的一小条彩带与积雪
                FillEllipse(c, nx, ny, 4.1 * scale, 3.8 * scale, C(gold, 0.52f));
                FillEllipse(c, nx - 1.2 * scale, ny - 2.7 * scale, 5.4 * scale, 1.6 * scale, C(0xFFFFFF, 0.86f));
                // 耳轴上的小雪花钉
                FillEllipse(c, cn.X, cn.Y - 17.5 * scale, 3.3 * scale, 3.3 * scale, C(0x4D3832));
                FillEllipse(c, cn.X, cn.Y - 17.5 * scale, 2.3 * scale, 2.3 * scale, C(gold));
                if (cn.Recoil > 0.22)
                {
                    double glowR = (8 + 8 * (1 - cn.Recoil)) * scale;
                    FillEllipse(c, ex + cn.Facing * 7 * scale, ey, glowR, glowR, C(0xFFF1CC, (float)(0.22 * cn.Recoil)));
                    Sparkle(c, ex + cn.Facing * 11 * scale, ey - 13 * scale, 3.0 * scale, w.Time, C(0xFFFCEB, (float)(0.9 * cn.Recoil)));
                    Sparkle(c, ex + cn.Facing * 17 * scale, ey - 4 * scale, 2.0 * scale, 1.1, C(0xFFF4D0, (float)(0.8 * cn.Recoil)));
                }
            }
        }

        // ============================================================ flying snowballs
        private void DrawShots(D2D1.DeviceContext c)
        {
            if (!w.Settings.SnowballsEnabled) return;
            for (int i = 0; i < w.Shots.Count; i++)
            {
                SnowballShot s = w.Shots[i];
                double r = s.R;
                if (s.Kind == 0)
                {
                    // 小伙伴手抛的小雪球后面带两点松散的雪粉。
                    FillEllipse(c, s.X - s.VX * 0.017, s.Y - s.VY * 0.017 + 1.5, r * 0.62, r * 0.52, C(0xEAF6FF, 0.46f));
                    FillEllipse(c, s.X - s.VX * 0.033, s.Y - s.VY * 0.033 + 3.2, r * 0.38, r * 0.34, C(0xF7FCFF, 0.28f));
                }
                RawMatrix3x2 old = SetLocal(c, s.X, s.Y, 1, 1, s.Spin);
                FillEllipse(c, r * 0.12, r * 0.13, r, r * 0.97, C(0xB9D8EE, 1f));
                FillEllipse(c, -r * 0.05, -r * 0.05, r * 0.95, r * 0.94, C(0xF9FDFF, 1f));
                FillEllipse(c, -r * 0.34, -r * 0.40, r * 0.38, r * 0.25, C(0xFFFFFF, 0.86f));
                StrokeEllipse(c, 0, 0, r, r, Math.Max(0.65, r * 0.10), C(0x9FC5DF, 0.84f));
                if (s.Kind != 0)
                {
                    // 大雪花弹上面刻着一颗金色的小星，转起来一闪一闪。
                    Star(c, 0, 1, r * 0.52, r * 0.23, 5, 0, C(0xF8BD58, 0.86f));
                    FillEllipse(c, -r * 0.25, 0, r * 0.13, r * 0.13, C(0xFFFFFF, 0.82f));
                }
                c.Transform = old;
                if (s.Kind != 0)
                {
                    Sparkle(c, s.X - r * 1.8 + Math.Sin(w.Time * 9 + s.Seed) * 2, s.Y - r * 1.4, r * 0.38, w.Time * 2 + s.Seed, C(0xFFF0C8, 0.76f));
                    Sparkle(c, s.X + r * 1.7, s.Y + r * 0.7, r * 0.24, w.Time * 1.4, C(0xFFFFFF, 0.58f));
                }
            }
        }
    }
}

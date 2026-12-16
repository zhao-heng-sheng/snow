using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using SharpDX;
using DXGI = SharpDX.DXGI;
using SharpDX.Direct2D1;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;
using Gdi = System.Drawing;

namespace SnowEffect
{
    public sealed partial class FestiveRenderer
    {
        // ============================================================ Santa's sleigh
        private void DrawSleigh(D2D1.DeviceContext c)
        {
            if (!w.Settings.Enabled) return;
            if (!w.Sleigh.Active) return;
            double sx = w.SleighX(), sy = w.SleighY();
            double scale = Math.Max(0.72, Math.Min(1.10, w.Height / 900.0));
            double dir = w.Sleigh.Direction >= 0 ? 1 : -1;
            double phase = w.Sleigh.Age * 16.0;
            RawMatrix3x2 old = SetLocal(c, sx, sy, dir * scale, scale, 0);

            // 雪橇划过夜空时留下的金粉与冰蓝星屑。
            for (int k = 0; k < 17; k++)
            {
                double tx = -88 - k * 12.5 + Math.Sin(k * 1.9 + w.Time * 1.3) * 8;
                double ty = 7 - k * 1.55 + Math.Sin(k * 2.7 + w.Time * 2.1) * 11;
                double fade = Math.Max(0.08, 1 - k / 17.0);
                Sparkle(c, tx, ty, (1.0 + (k * 7 % 5) * 0.35) * (0.55 + 0.45 * fade), w.Time * 0.25 + k,
                    C(k % 3 == 0 ? 0xFFF4C7 : 0xE3F4FF, (float)(0.60 * fade)));
            }

            // 远处的第一只驯鹿先画，鲁道夫的红鼻子再亮起来。
            DrawReindeerLocal(c, 96, -7.0, 0.79, phase + 1.6, false);
            DrawReindeerLocal(c, 54, -2.5, 0.94, phase, true);

            // 缰绳：从圣诞老人伸出的手握着的缰绳垂到驯鹿颈间的小铜铃。
            double handX = -6.5, handY = -26.0;
            double[] deerX = { 54.0, 96.0 };
            double[] deerY = { -2.5, -7.0 };
            double[] deerS = { 0.94, 0.79 };
            for (int d = 0; d < 2; d++)
            {
                double ex = deerX[d] + 15.5 * deerS[d], ey = deerY[d] - 10.5 * deerS[d];
                double cx = (handX + ex) * 0.50, cy = Math.Min(handY, ey) - 12.0 + d * 3.0;
                double px = handX, py = handY;
                for (int k = 1; k <= 15; k++)
                {
                    double t = k / 15.0, u = 1 - t;
                    double x = u * u * handX + 2 * u * t * cx + t * t * ex;
                    double y = u * u * handY + 2 * u * t * cy + t * t * ey;
                    Line(c, px, py, x, y, 0.95, C(0xD5A870, 0.80f));
                    if (k == 4 || k == 8 || k == 12) FillEllipse(c, x, y, 1.35, 1.35, C(0xF7D076, 0.94f));
                    px = x; py = y;
                }
            }

            // ---------- 雪橇的远侧滑轨、近侧滑轨
            Line(c, -70, 5.8, -22, 5.8, 2.2, C(0xB8854D, 0.65f));
            Line(c, -76, 7.5, -62, 10.0, 2.0, C(0xD6A552, 0.92f));
            Line(c, -62, 10.0, -21, 10.0, 3.2, C(0xF3CB78, 0.98f));
            Line(c, -21, 10.0, -11.5, 8.3, 3.2, C(0xF6D184, 0.98f));
            Line(c, -11.5, 8.3, -7.5, 3.4, 2.9, C(0xF3CB78, 0.98f));
            Line(c, -7.5, 3.4, -8.5, -2.2, 2.7, C(0xF6D184, 0.98f));
            // 两根撑杆
            Line(c, -53, 9.5, -52, -4, 2.0, C(0xE1B35F, 0.96f));
            Line(c, -29, 9.5, -29, -4, 2.0, C(0xE1B35F, 0.96f));
            FillEllipse(c, -52, 9.5, 2.4, 2.4, C(0xC9904D));
            FillEllipse(c, -29, 9.5, 2.4, 2.4, C(0xC9904D));

            // ---------- 红色天鹅绒船身，前低后高，尾部像一片卷起的红叶
            FillEllipse(c, -60, -9.0, 11.5, 18.5, C(0xB93F52, 0.98f));
            FillEllipse(c, -61, -9.5, 9.4, 16.8, C(0xE65B66, 0.98f));
            RRect(c, -64, -15.5, 55, 23.5, 11.0, C(0xC54255, 0.99f));
            RRect(c, -62.5, -16.0, 53, 20.2, 10.0, C(0xE65B66, 0.99f));
            RRect(c, -61, -15.2, 49, 5.0, 2.5, C(0xFF8B8A, 0.55f));
            // 船头的卷翘装饰和一点点雪花
            Line(c, -12.5, -9.5, -7.0, -13.5, 4.4, C(0xC54255, 0.98f));
            Line(c, -7.0, -13.5, -5.5, -19.5, 4.0, C(0xE65B66, 0.98f));
            Line(c, -5.5, -19.5, -9.0, -23.0, 3.2, C(0xF3CB78, 0.98f));
            FillEllipse(c, -9.6, -23.4, 2.2, 2.2, C(0xFFE7A6));
            RRect(c, -66, -16.7, 58, 3.0, 1.5, C(0xF9D17C, 0.98f));
            // 侧面菱形装饰和金色小星星
            Star(c, -35, -5.6, 3.4, 1.45, 5, 0, C(0xFFE6A5, 0.92f));
            FillEllipse(c, -46, -5.0, 1.2, 1.2, C(0xFFE6A5, 0.85f));
            FillEllipse(c, -25, -4.2, 1.0, 1.0, C(0xFFE6A5, 0.85f));

            // ---------- 车尾堆成小山的礼物
            DrawTinyGift(c, -54, -34.0, 12.5, 12.0, 2);
            DrawTinyGift(c, -42.0, -30.0, 10.5, 10.0, 1);
            DrawTinyGift(c, -50.5, -44.0, 9.0, 8.2, 4);
            DrawTinyGift(c, -37.0, -39.0, 7.6, 7.0, 5);

            // 可选的圣诞老人同行；关闭后保留驯鹿雪橇、灯笼、礼物与红鼻光晕。
            if (w.Settings.SantaWithReindeer)
            {
            // ---------- 圣诞老人：红帽子、白胡子、圆滚滚的肚子，手里攥着缰绳
            FillEllipse(c, -24.5, -23.5, 11.5, 13.2, C(0xC64555, 0.99f));
            FillEllipse(c, -25.5, -24.0, 10.0, 11.8, C(0xEB5A64, 0.99f));
            RRect(c, -35.5, -22.3, 20.5, 4.1, 1.6, C(0x463532, 0.98f));
            RRect(c, -27.3, -23.0, 4.6, 5.3, 1.2, C(0xFFD36D, 0.99f));
            // 伸出的胳膊与红手套
            Line(c, -20.0, -29.5, -7.6, -27.4, 7.0, C(0xE9505F, 0.99f));
            FillEllipse(c, -8.6, -27.6, 4.1, 3.9, C(0xFBFDFF, 0.98f));
            FillEllipse(c, -5.8, -27.0, 3.1, 3.0, C(0xE95661, 0.98f));
            // 黑靴子
            RRect(c, -19.0, -14.5, 13, 6.2, 3.1, C(0x3D3436, 0.98f));
            FillEllipse(c, -7.8, -10.8, 4.2, 3.1, C(0x352E31, 0.98f));
            RRect(c, -22.0, -14.2, 5, 5.0, 2.0, C(0xF8E8D2, 0.97f));
            // 脸、眼睛、圆鼻头
            FillEllipse(c, -18.2, -38.4, 8.6, 8.2, C(0xFFD5B6, 1f));
            FillEllipse(c, -19.8, -38.0, 2.0, 1.7, C(0xFFA7A1, 0.58f));
            FillEllipse(c, -13.8, -39.0, 1.05, 1.15, C(0x3C2D31, 0.95f));
            FillEllipse(c, -14.0, -39.4, 0.34, 0.34, C(0xFFFFFF, 0.95f));
            FillEllipse(c, -12.0, -37.0, 2.25, 2.05, C(0xF09083, 0.96f));
            // 大胡子：一团一团软乎乎的雪白
            FillEllipse(c, -15.8, -34.2, 7.8, 7.4, C(0xFDFEFF, 0.99f));
            FillEllipse(c, -12.5, -35.8, 4.5, 4.0, C(0xFFFFFF, 0.99f));
            FillEllipse(c, -11.8, -32.4, 4.4, 3.8, C(0xFCFEFF, 0.98f));
            FillEllipse(c, -18.0, -30.8, 4.0, 3.8, C(0xF3F8FD, 0.95f));
            // 红帽子，毛绒帽檐与雪球
            FillEllipse(c, -19.0, -46.5, 9.3, 6.8, C(0xE9505E, 0.99f));
            Poly(c, C(0xE9505E, 0.99f), -13.5, -49.3, -3.8, -48.5, -1.0, -40.8, -7.3, -42.8, -9.7, -46.0);
            Poly(c, C(0xFF7F86, 0.55f), -23.0, -48.8, -19.2, -51.0, -15.5, -48.0, -18.5, -47.0);
            FillEllipse(c, 0.0, -40.2, 3.0, 2.9, C(0xFFFFFF, 0.99f));
            RRect(c, -28.3, -44.9, 19.6, 4.2, 2.1, C(0xFFFDF7, 0.99f));
            }
            // 雪橇前挂着的小灯笼
            FillEllipse(c, -8.5, -14.5, 10.5, 10.5, C(0xFFDE8C, 0.13f));
            FillEllipse(c, -8.5, -14.5, 6.2, 6.2, C(0xFFE9AC, 0.24f));
            Line(c, -8.0, -20.2, -8.5, -22.3, 1.1, C(0xE8BF71, 0.95f));
            RRect(c, -12.3, -19.7, 7.6, 8.2, 2.2, C(0xE1A349, 0.99f));
            RRect(c, -11.2, -18.8, 5.4, 6.4, 1.8, C(0xFFE7A0, 0.98f));
            FillEllipse(c, -8.8, -15.6, 1.7, 1.7, C(0xFFFFFF, 0.92f));

            c.Transform = old;
            // 最前方领路的红鼻子光晕：位置随雪橇一起平移，但不用翻转局部坐标。
            double nx = sx + dir * scale * 137.0, ny = sy + scale * 2.6;
            double pulse = 0.72 + 0.28 * Math.Sin(w.Time * 5.0);
            FillEllipse(c, nx, ny, 12 * scale, 12 * scale, C(0xFF746B, (float)(0.13 * pulse)));
            FillEllipse(c, nx, ny, 6 * scale, 6 * scale, C(0xFFABA0, (float)(0.20 * pulse)));
            Sparkle(c, nx - 18 * scale, ny - 29 * scale, 2.0 * scale, w.Time * 0.4, C(0xFFF4D0, 0.75f));
        }

        private void DrawTinyGift(D2D1.DeviceContext c, double x, double y, double ww, double hh, int ci)
        {
            uint col = GiftColors[ci % GiftColors.Length];
            uint dark = DarkColors[ci % DarkColors.Length];
            uint rib = RibbonColors[ci % RibbonColors.Length];
            RRect(c, x, y, ww, hh, 2.1, C(dark));
            RRect(c, x + 0.6, y + 0.4, ww - 1.2, hh - 1.0, 1.8, C(col));
            RRect(c, x + 0.9, y + 1.0, ww - 1.8, 2.4, 1.0, C(LightColors[ci % LightColors.Length], 0.60f));
            RRect(c, x + ww * 0.5 - 1.2, y + 0.4, 2.4, hh - 1.0, 0.7, C(rib, 0.93f));
            RRect(c, x + 0.8, y + hh * 0.48, ww - 1.6, 2.2, 0.7, C(rib, 0.92f));
            FillEllipse(c, x + ww * 0.5 - 2.1, y - 1.0, 2.3, 1.8, C(rib));
            FillEllipse(c, x + ww * 0.5 + 2.1, y - 1.0, 2.3, 1.8, C(rib));
            FillEllipse(c, x + ww * 0.5, y - 0.8, 1.2, 1.2, C(0xFFF8E8));
        }

        private void DrawReindeerLocal(D2D1.DeviceContext c, double ox, double oy, double sc, double run, bool lead)
        {
            long coat = lead ? 0x9C694C : 0x8D5C46;
            long dark = lead ? 0x754B3B : 0x6E4638;
            long light = lead ? 0xCE9B7A : 0xBE8B6B;
            double stride = Math.Sin(run) * 5.4 * sc;
            double strideY = Math.Cos(run) * 2.5 * sc;
            // 远侧两条腿
            Line(c, ox - 10 * sc, oy - 1 * sc, ox - 24 * sc - stride, oy + 12 * sc - strideY, 3.0 * sc, C(dark, 0.93f));
            Line(c, ox + 10 * sc, oy - 1 * sc, ox + 24 * sc + stride, oy + 10 * sc + strideY, 3.0 * sc, C(dark, 0.93f));
            FillEllipse(c, ox - 24 * sc - stride, oy + 12 * sc - strideY, 2.2 * sc, 1.6 * sc, C(0x3F3232, 0.95f));
            FillEllipse(c, ox + 24 * sc + stride, oy + 10 * sc + strideY, 2.2 * sc, 1.6 * sc, C(0x3F3232, 0.95f));
            // 小尾巴和滚圆的身体
            FillEllipse(c, ox - 17.5 * sc, oy - 7 * sc, 3.8 * sc, 4.2 * sc, C(0xF3E2CE, 0.97f));
            FillEllipse(c, ox, oy - 3.5 * sc, 18.0 * sc, 9.4 * sc, C(coat, 0.99f));
            FillEllipse(c, ox + 1.0 * sc, oy - 1.0 * sc, 13.0 * sc, 5.8 * sc, C(light, 0.56f));
            // 近侧两条腿（有节奏地一蹬一收）
            Line(c, ox - 9 * sc, oy + 1 * sc, ox - 20 * sc + stride, oy + 15 * sc + strideY, 3.4 * sc, C(coat, 0.99f));
            Line(c, ox + 9 * sc, oy + 1 * sc, ox + 20 * sc - stride, oy + 14 * sc - strideY, 3.4 * sc, C(coat, 0.99f));
            FillEllipse(c, ox - 20 * sc + stride, oy + 15 * sc + strideY, 2.5 * sc, 1.8 * sc, C(0x423331, 0.96f));
            FillEllipse(c, ox + 20 * sc - stride, oy + 14 * sc - strideY, 2.5 * sc, 1.8 * sc, C(0x423331, 0.96f));
            // 脖子与头
            Line(c, ox + 10.5 * sc, oy - 6 * sc, ox + 21 * sc, oy - 21 * sc, 8.8 * sc, C(coat, 0.99f));
            FillEllipse(c, ox + 16.5 * sc, oy - 13 * sc, 5.8 * sc, 6.7 * sc, C(light, 0.50f));
            FillEllipse(c, ox + 25 * sc, oy - 24 * sc, 8.8 * sc, 6.6 * sc, C(coat, 0.99f));
            FillEllipse(c, ox + 31.5 * sc, oy - 21.6 * sc, 5.7 * sc, 4.5 * sc, C(light, 0.97f));
            FillEllipse(c, ox + 20 * sc, oy - 29 * sc, 2.5 * sc, 4.5 * sc, C(dark, 0.98f));
            FillEllipse(c, ox + 21.2 * sc, oy - 29.5 * sc, 1.2 * sc, 2.5 * sc, C(0xE8AFA5, 0.65f));
            // 温柔的眼睛
            FillEllipse(c, ox + 26.1 * sc, oy - 25.8 * sc, 1.1 * sc, 1.25 * sc, C(0x30282C, 0.98f));
            FillEllipse(c, ox + 25.8 * sc, oy - 26.15 * sc, 0.36 * sc, 0.36 * sc, C(0xFFFFFF, 0.96f));
            // 一撮深棕色的鬃毛
            FillEllipse(c, ox + 17.4 * sc, oy - 18.2 * sc, 2.1 * sc, 4.3 * sc, C(dark, 0.90f));
            FillEllipse(c, ox + 19.5 * sc, oy - 14.7 * sc, 1.6 * sc, 3.0 * sc, C(dark, 0.78f));
            // 鹿角：像落了一层霜的树枝
            uint horn = 0xEBD2AD;
            Line(c, ox + 23 * sc, oy - 28.5 * sc, ox + 20.5 * sc, oy - 39.5 * sc, 1.65 * sc, C(horn, 0.96f));
            Line(c, ox + 21.5 * sc, oy - 34.5 * sc, ox + 16.0 * sc, oy - 37.5 * sc, 1.35 * sc, C(horn, 0.96f));
            Line(c, ox + 21.5 * sc, oy - 36.0 * sc, ox + 25.2 * sc, oy - 40.8 * sc, 1.35 * sc, C(horn, 0.96f));
            Line(c, ox + 20.5 * sc, oy - 39.0 * sc, ox + 18.5 * sc, oy - 43.3 * sc, 1.35 * sc, C(horn, 0.96f));
            Line(c, ox + 24.8 * sc, oy - 28.5 * sc, ox + 27.5 * sc, oy - 38.2 * sc, 1.5 * sc, C(0xD9B990, 0.94f));
            Line(c, ox + 26.0 * sc, oy - 33.0 * sc, ox + 30.0 * sc, oy - 36.0 * sc, 1.25 * sc, C(0xD9B990, 0.94f));
            FillEllipse(c, ox + 18.2 * sc, oy - 43.4 * sc, 1.2 * sc, 1.2 * sc, C(0xF7F2E8, 0.98f));
            FillEllipse(c, ox + 25.0 * sc, oy - 40.8 * sc, 1.1 * sc, 1.1 * sc, C(0xF7F2E8, 0.95f));
            FillEllipse(c, ox + 16.0 * sc, oy - 37.5 * sc, 1.0 * sc, 1.0 * sc, C(0xF7F2E8, 0.95f));
            // 红鼻子鲁道夫，自带一圈暖红光晕
            double noseX = ox + 36.5 * sc, noseY = oy - 21.9 * sc;
            if (lead)
            {
                double tw = 0.76 + 0.24 * Math.Sin(w.Time * 4.2);
                FillEllipse(c, noseX, noseY, 7.0 * sc, 7.0 * sc, C(0xFF6D68, (float)(0.16 * tw)));
                FillEllipse(c, noseX, noseY, 4.1 * sc, 4.1 * sc, C(0xFF8A80, (float)(0.25 * tw)));
            }
            FillEllipse(c, noseX, noseY, 2.6 * sc, 2.5 * sc, lead ? C(0xFF5E5C, 0.99f) : C(0xE68C72, 0.95f));
            FillEllipse(c, noseX - 0.7 * sc, noseY - 0.8 * sc, 0.8 * sc, 0.7 * sc, C(0xFFFFFF, 0.80f));
            // 红色项圈和金色铜铃
            Line(c, ox + 13.8 * sc, oy - 15.5 * sc, ox + 19.8 * sc, oy - 6.9 * sc, 2.5 * sc, C(0xD95358, 0.98f));
            FillEllipse(c, ox + 16.0 * sc, oy - 10.5 * sc, 2.4 * sc, 2.4 * sc, C(0xF8CB64, 0.98f));
            FillEllipse(c, ox + 15.4 * sc, oy - 11.0 * sc, 0.75 * sc, 0.75 * sc, C(0xFFFFFF, 0.85f));
        }

        // ============================================================ fireworks
        private void FireDot(D2D1.DeviceContext c, double x, double y, double size, uint col, float alpha)
        {
            if (alpha <= 0.004f) return;
            FillEllipse(c, x, y, size * 2.5, size * 2.5, C(col, alpha * 0.13f));
            FillEllipse(c, x, y, size * 1.42, size * 1.42, C(col, alpha * 0.48f));
            FillEllipse(c, x, y, size, size, C(col, alpha));
            if (size > 1.7) FillEllipse(c, x - size * 0.25, y - size * 0.25, size * 0.38, size * 0.38, C(0xFFFFFF, alpha * 0.80f));
        }

        private uint FirePick(FireworkBurst f, int i, int count)
        {
            return FireColors[((int)(Math.Abs(f.Hue) * 10) + (i % count) + FireColors.Length) % FireColors.Length];
        }

        private void DrawFireworks(D2D1.DeviceContext c)
        {
            if (!w.Settings.FireworksEnabled) return;
            for (int fi = 0; fi < w.Fireworks.Count; fi++)
            {
                FireworkBurst f = w.Fireworks[fi];
                double t = f.Age / Math.Max(0.1, f.Life);
                if (t <= 0 || t >= 1) continue;
                double ease = 1 - Math.Pow(1 - t, 3);
                double prevT = Math.Max(0, t - 0.085);
                double prevEase = 1 - Math.Pow(1 - prevT, 3);
                float fade = (float)Math.Pow(Math.Max(0, 1 - t), 1.3);
                float fadePrev = (float)Math.Pow(Math.Max(0, 1 - prevT), 1.3);
                double R = f.Radius;
                int count = f.ColorCount <= 0 ? 2 : f.ColorCount;
                double size = Math.Max(1.8, R / 34.0);
                // 绽放瞬间的一团柔光
                if (t < 0.24)
                {
                    double k = 1 - t / 0.24;
                    FillEllipse(c, f.X, f.Y, R * (0.26 + t * 0.95), R * (0.26 + t * 0.95), C(FirePick(f, 0, count), (float)(0.12 * k)));
                    FillEllipse(c, f.X, f.Y, R * 0.14 * k + 8, R * 0.14 * k + 8, C(0xFFF7DD, (float)(0.32 * k)));
                }
                switch (f.Shape)
                {
                    case 1: // 双环：一大一小两圈交错颜色
                        for (int ring = 0; ring < 2; ring++)
                        {
                            int n = ring == 0 ? 22 : 14;
                            double radiusFactor = ring == 0 ? 1.0 : 0.56;
                            for (int i = 0; i < n; i++)
                            {
                                double ang = i * Math.PI * 2.0 / n + ring * 0.17 + f.Seed;
                                double wob = 0.94 + 0.06 * Math.Sin(i * 2.7 + f.Seed);
                                double pr = R * radiusFactor * wob;
                                double x = f.X + Math.Cos(ang) * pr * ease;
                                double y = f.Y + Math.Sin(ang) * pr * ease + 12 * t * t;
                                double px = f.X + Math.Cos(ang) * pr * prevEase;
                                double py = f.Y + Math.Sin(ang) * pr * prevEase + 12 * prevT * prevT;
                                FireDot(c, px, py, size * 0.82, FirePick(f, i + ring, count), fadePrev * 0.52f);
                                FireDot(c, x, y, size * (ring == 0 ? 1.0 : 0.82), FirePick(f, i + ring, count), fade);
                            }
                        }
                        break;
                    case 2: // 垂柳：金丝一样的弧线，越落越低
                        for (int i = 0; i < 20; i++)
                        {
                            double ang = i * Math.PI * 2.0 / 20 + f.Seed;
                            double rr = R * (0.62 + 0.29 * Math.Sin(i * 1.7 + f.Seed));
                            double fall = t * t * 96.0, pfall = prevT * prevT * 96.0;
                            double x = f.X + Math.Cos(ang) * rr * ease;
                            double y = f.Y + Math.Sin(ang) * rr * ease + fall;
                            double px = f.X + Math.Cos(ang) * rr * prevEase;
                            double py = f.Y + Math.Sin(ang) * rr * prevEase + pfall;
                            FireDot(c, px, py, size * 0.80, FirePick(f, i, count), fadePrev * 0.55f);
                            FireDot(c, x, y, size * 0.92, FirePick(f, i % 3, count), fade * 0.95f);
                            // 拖得更长一点的流苏尾巴
                            FireDot(c, f.X + Math.Cos(ang) * rr * (ease * 0.93), f.Y + Math.Sin(ang) * rr * (ease * 0.93) + fall * 0.72, size * 0.62, FirePick(f, i, count), fade * 0.44f);
                        }
                        break;
                    case 3: // 六角雪花：六条主臂，加上羽状分叉
                        for (int arm = 0; arm < 6; arm++)
                        {
                            double ang = arm * Math.PI / 3 + f.Seed * 0.3;
                            for (int j = 1; j <= 6; j++)
                            {
                                double frac = j / 6.0;
                                double rr = R * frac * 0.94;
                                double x = f.X + Math.Cos(ang) * rr * ease;
                                double y = f.Y + Math.Sin(ang) * rr * ease + 8 * t * t;
                                double px = f.X + Math.Cos(ang) * rr * prevEase;
                                double py = f.Y + Math.Sin(ang) * rr * prevEase + 8 * prevT * prevT;
                                FireDot(c, px, py, size * 0.72, FirePick(f, arm, count), fadePrev * 0.52f);
                                FireDot(c, x, y, size * (1.06 - frac * 0.20), FirePick(f, arm + (j % 2), count), fade);
                                if (j >= 2 && j <= 5)
                                {
                                    double bl = R * 0.115;
                                    for (int s = -1; s <= 1; s += 2)
                                    {
                                        double ba = ang + s * Math.PI / 3.0;
                                        double bx = f.X + (Math.Cos(ang) * rr + Math.Cos(ba) * bl) * ease;
                                        double by = f.Y + (Math.Sin(ang) * rr + Math.Sin(ba) * bl) * ease + 8 * t * t;
                                        FireDot(c, bx, by, size * 0.70, FirePick(f, arm + 1, count), fade * 0.78f);
                                    }
                                }
                            }
                        }
                        FireDot(c, f.X, f.Y, size * 1.35, FirePick(f, 1, count), fade);
                        break;
                    default: // 0 秋菊：一圈蓬松的放射花丝
                        for (int i = 0; i < 28; i++)
                        {
                            double ang = i * 2.39996322972865 + f.Seed;
                            double factor = 0.70 + 0.30 * Math.Sin(i * 1.73 + f.Seed);
                            double rr = R * factor;
                            double x = f.X + Math.Cos(ang) * rr * ease;
                            double y = f.Y + Math.Sin(ang) * rr * ease + 25 * t * t;
                            double px = f.X + Math.Cos(ang) * rr * prevEase;
                            double py = f.Y + Math.Sin(ang) * rr * prevEase + 25 * prevT * prevT;
                            FireDot(c, px, py, size * (0.68 + 0.25 * factor), FirePick(f, i, count), fadePrev * 0.54f);
                            FireDot(c, x, y, size * (0.78 + 0.32 * factor), FirePick(f, i, count), fade);
                            if (i % 4 == 0) Sparkle(c, x, y, size * 1.4 * fade, w.Time + i, C(0xFFFCE4, fade * 0.74f));
                        }
                        break;
                }
            }
        }

        // ============================================================ snow puffs, sparkles, confetti, hearts
        private void DrawParticles(D2D1.DeviceContext c)
        {
            for (int i = 0; i < w.Particles.Count; i++)
            {
                FxParticle p = w.Particles[i];
                double lf = p.MaxLife > 0 ? p.Life / p.MaxLife : 0;
                if (lf <= 0) continue;
                double appear = Math.Min(1.0, (1 - lf) * 8.0);
                double fade = Math.Max(0.0, Math.Min(1.0, lf * 1.65)) * appear;
                double progress = 1 - lf;
                switch (p.Kind)
                {
                    case 0: // 雪雾
                        {
                            uint pc = p.ColorIndex >= 0 ? FireColors[p.ColorIndex % FireColors.Length] : 0xE7F5FF;
                            double rr = p.Size * (0.5 + 0.9 * progress);
                            FillEllipse(c, p.X, p.Y, rr * 1.25, rr, C(pc, (float)(fade * 0.16)));
                            FillEllipse(c, p.X - rr * 0.25, p.Y - rr * 0.18, rr * 0.76, rr * 0.64, C(0xF3FAFF, (float)(fade * 0.24)));
                            FillEllipse(c, p.X + rr * 0.28, p.Y + rr * 0.12, rr * 0.56, rr * 0.48, C(0xD8ECFA, (float)(fade * 0.16)));
                        }
                        break;
                    case 1: // 星屑闪烁
                        Sparkle(c, p.X, p.Y, p.Size * (0.55 + 0.55 * Math.Sin(Math.PI * lf)), p.Rot, C(FireColors[Math.Abs(p.ColorIndex) % FireColors.Length], (float)fade));
                        break;
                    case 2: // 彩纸
                        {
                            uint pc = FireColors[Math.Abs(p.ColorIndex) % FireColors.Length];
                            RawMatrix3x2 old = SetLocal(c, p.X, p.Y, 1, 1, p.Rot);
                            RRect(c, -p.Size, -p.Size * 0.36, p.Size * 2, p.Size * 0.72, p.Size * 0.25, C(pc, (float)fade));
                            RRect(c, -p.Size * 0.78, -p.Size * 0.24, p.Size * 1.3, p.Size * 0.20, p.Size * 0.10, C(0xFFFFFF, (float)(fade * 0.42)));
                            c.Transform = old;
                        }
                        break;
                    case 3: // 爱心与小音符
                        {
                            uint pc = FireColors[Math.Abs(p.ColorIndex + 2) % FireColors.Length];
                            if ((p.ColorIndex & 1) == 0)
                            {
                                Heart(c, p.X, p.Y, p.Size * 2.0, p.Rot, C(pc, (float)fade));
                                FillEllipse(c, p.X - p.Size * 0.30, p.Y - p.Size * 0.32, p.Size * 0.19, p.Size * 0.13, C(0xFFFFFF, (float)(fade * 0.72)));
                            }
                            else
                            {
                                RawMatrix3x2 old = SetLocal(c, p.X, p.Y, 1, 1, p.Rot);
                                FillEllipse(c, -p.Size * 0.18, p.Size * 0.28, p.Size * 0.40, p.Size * 0.29, C(pc, (float)fade));
                                Line(c, p.Size * 0.15, p.Size * 0.22, p.Size * 0.15, -p.Size * 0.68, Math.Max(1.3, p.Size * 0.20), C(pc, (float)fade));
                                RRect(c, p.Size * 0.10, -p.Size * 0.72, p.Size * 0.60, p.Size * 0.25, p.Size * 0.10, C(0xFFF3CA, (float)(fade * 0.96)));
                                c.Transform = old;
                            }
                        }
                        break;
                    case 4: // 炮口的小烟圈
                        {
                            double rr = p.Size * (0.62 + 0.72 * progress);
                            FillEllipse(c, p.X, p.Y, rr * 1.1, rr, C(0xE9E2DB, (float)(fade * 0.13)));
                            StrokeEllipse(c, p.X, p.Y, rr, rr * 0.86, Math.Max(1.0, rr * 0.20), C(0xFCF8F2, (float)(fade * 0.22)));
                        }
                        break;
                    case 5: // 冰晶小雪花
                        {
                            RawMatrix3x2 old = SetLocal(c, p.X, p.Y, 1, 1, p.Rot);
                            long pc = p.ColorIndex % 3 == 0 ? 0xFFF7D8 : 0xD9F2FF;
                            for (int a = 0; a < 3; a++)
                            {
                                double ang = a * Math.PI / 3.0;
                                double dx = Math.Cos(ang) * p.Size, dy = Math.Sin(ang) * p.Size;
                                Line(c, -dx, -dy, dx, dy, Math.Max(0.8, p.Size * 0.12), C(pc, (float)fade));
                            }
                            FillEllipse(c, 0, 0, p.Size * 0.30, p.Size * 0.30, C(0xFFFFFF, (float)fade));
                            c.Transform = old;
                        }
                        break;
                    case 6: // 礼物星屑
                        Sparkle(c, p.X, p.Y, p.Size * (0.6 + 0.4 * Math.Sin(Math.PI * lf)), p.Rot, C(FireColors[Math.Abs(p.ColorIndex + 1) % FireColors.Length], (float)fade));
                        FillEllipse(c, p.X + p.Size * 0.3, p.Y, p.Size * 0.26, p.Size * 0.26, C(0xFFFFFF, (float)(fade * 0.7)));
                        break;
                }
            }
        }

        // ============================================================ toast cards (small GDI+ text sprites on top of D2D)
        private sealed class ToastSprite : IDisposable
        {
            public D2D1.Bitmap1 TitleBmp;
            public D2D1.Bitmap1 SubBmp;
            public int TW, TH, SW, SH;
            public double Width;
            public void Dispose()
            {
                try { if (TitleBmp != null) TitleBmp.Dispose(); } catch { }
                try { if (SubBmp != null) SubBmp.Dispose(); } catch { }
                TitleBmp = null; SubBmp = null;
            }
        }

        private static D2D1.Bitmap1 MakeTextBitmap(GpuContext gpu, string text, float pixelSize, Gdi.FontStyle style, uint rgb, out int outW, out int outH)
        {
            outW = 1; outH = 1;
            if (string.IsNullOrEmpty(text)) return null;
            using (Gdi.Bitmap probe = new Gdi.Bitmap(1, 1, Gdi.Imaging.PixelFormat.Format32bppPArgb))
            using (Gdi.Graphics pg = Gdi.Graphics.FromImage(probe))
            using (Gdi.Font font = new Gdi.Font("Microsoft YaHei UI", pixelSize, style, Gdi.GraphicsUnit.Pixel))
            using (Gdi.StringFormat sf = Gdi.StringFormat.GenericTypographic)
            {
                sf.FormatFlags |= Gdi.StringFormatFlags.NoWrap | Gdi.StringFormatFlags.MeasureTrailingSpaces;
                Gdi.SizeF measured = pg.MeasureString(text, font, new Gdi.SizeF(2000, 200), sf);
                int w = Math.Max(1, (int)Math.Ceiling(measured.Width) + 3);
                int h = Math.Max(1, (int)Math.Ceiling(font.GetHeight(pg)) + 2);
                using (Gdi.Bitmap bmp = new Gdi.Bitmap(w, h, Gdi.Imaging.PixelFormat.Format32bppPArgb))
                using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
                using (Gdi.SolidBrush sb = new Gdi.SolidBrush(Gdi.Color.FromArgb((int)((rgb >> 16) & 255), (int)((rgb >> 8) & 255), (int)(rgb & 255))))
                {
                    g.Clear(Gdi.Color.Transparent);
                    g.TextRenderingHint = Gdi.Text.TextRenderingHint.AntiAlias;
                    g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawString(text, font, sb, 0f, 0f, sf);
                    Gdi.Imaging.BitmapData data = bmp.LockBits(new Gdi.Rectangle(0, 0, w, h), Gdi.Imaging.ImageLockMode.ReadOnly, Gdi.Imaging.PixelFormat.Format32bppPArgb);
                    byte[] bytes = new byte[Math.Abs(data.Stride) * h];
                    try { Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); } finally { bmp.UnlockBits(data); }
                    D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
                    props.PixelFormat = new D2D1.PixelFormat(DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
                    props.DpiX = 96; props.DpiY = 96;
                    props.BitmapOptions = D2D1.BitmapOptions.None;
                    using (DataStream stream = new DataStream(bytes.Length, true, true))
                    {
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Position = 0;
                        D2D1.Bitmap1 result = new D2D1.Bitmap1(gpu.Context, new SharpDX.Size2(w, h), stream, Math.Abs(data.Stride), props);
                        outW = w; outH = h;
                        return result;
                    }
                }
            }
        }

        private ToastSprite GetToastSprite(ToastNote note)
        {
            ToastSprite sp;
            if (toastCache.TryGetValue(note, out sp)) return sp;
            if (textDisabled) return null;
            try
            {
                sp = new ToastSprite();
                sp.TitleBmp = MakeTextBitmap(gpu, note.Title ?? "", 13.5f, Gdi.FontStyle.Bold, 0x5A3C38, out sp.TW, out sp.TH);
                sp.SubBmp = MakeTextBitmap(gpu, note.Sub ?? "", 10.8f, Gdi.FontStyle.Regular, 0x8C6C62, out sp.SW, out sp.SH);
                sp.Width = Math.Max(220, Math.Max(sp.TW, sp.SW) + 82);
                toastCache[note] = sp;
                return sp;
            }
            catch (Exception ex)
            {
                textDisabled = true;
                DebugLog.Write("festive toast text disabled: " + ex.GetType().Name + " " + ex.Message);
                if (sp != null) sp.Dispose();
                return null;
            }
        }

        private void DrawToasts(D2D1.DeviceContext c)
        {
            if (w.Toasts.Count == 0)
            {
                if (toastCache.Count > 0) ClearToastCache(new HashSet<ToastNote>());
                return;
            }
            HashSet<ToastNote> live = new HashSet<ToastNote>();
            int shown = 0;
            uint[] badges = { 0x75BFE7, 0x7BCBAC, 0xF49A9B, 0xF2C260, 0xB29EEA };
            for (int i = w.Toasts.Count - 1; i >= 0 && shown < 3; i--)
            {
                ToastNote note = w.Toasts[i];
                if (note.Age > note.Life) continue;
                live.Add(note);
                ToastSprite sp = GetToastSprite(note);
                double cardW = sp != null ? sp.Width : 228.0;
                double cardH = 54.0;
                double inT = Math.Min(1.0, Math.Max(0.0, note.Age / 0.28));
                double slideIn = (1 - (1 - Math.Pow(1 - inT, 3))) * 17.0;
                double fadeOut = Math.Min(1.0, Math.Max(0.0, (note.Life - note.Age) / 0.48));
                double alpha = fadeOut * (0.35 + 0.65 * inT);
                double x = (w.Width - cardW) * 0.5;
                double y = w.Height - 108.0 - shown * (cardH + 9.0) + slideIn + (1 - fadeOut) * 13.0;
                shown++;
                // 柔和投影
                RRect(c, x + 1.5, y + 4.0, cardW, cardH, 20, C(0x3D2C2C, (float)(0.11 * alpha)));
                RRect(c, x + 3.0, y + 7.0, cardW - 6.0, cardH, 20, C(0x3D2C2C, (float)(0.06 * alpha)));
                // 奶油色的卡片与一圈蜂蜜色细描边
                RRect(c, x, y, cardW, cardH, 20, C(0xFFFBF4, (float)(0.94 * alpha)));
                StrokeRRect(c, x + 0.7, y + 0.7, cardW - 1.4, cardH - 1.4, 19.5, 1.25, C(0xEACFA8, (float)(0.88 * alpha)));
                // 左边的小圆徽章与高光
                uint bc = badges[Math.Abs(note.Icon) % badges.Length];
                FillEllipse(c, x + 29, y + 27, 17.5, 17.5, C(bc, (float)(0.97 * alpha)));
                FillEllipse(c, x + 26.5, y + 22.5, 11.5, 9.0, C(0xFFFFFF, (float)(0.18 * alpha)));
                DrawToastIcon(c, note.Icon, x + 29, y + 27, (float)alpha);
                if (sp != null)
                {
                    double contentH = sp.TH + (note.Sub != null ? sp.SH - 2 : 0);
                    double ty = y + (cardH - contentH) * 0.5 + 0.5;
                    if (sp.TitleBmp != null)
                        c.DrawBitmap(sp.TitleBmp, new RawRectangleF((float)(x + 55), (float)ty, (float)(x + 55 + sp.TW), (float)(ty + sp.TH)), (float)alpha, D2D1.BitmapInterpolationMode.Linear);
                    if (sp.SubBmp != null)
                        c.DrawBitmap(sp.SubBmp, new RawRectangleF((float)(x + 55), (float)(ty + sp.TH - 1), (float)(x + 55 + sp.SW), (float)(ty + sp.TH - 1 + sp.SH)), (float)(alpha * 0.98), D2D1.BitmapInterpolationMode.Linear);
                }
                else
                {
                    // 文字不可用时的备用小装饰：三颗圆润的雪团。
                    FillEllipse(c, x + 68, y + 26, 10, 10, C(0xFFFFFF, (float)(0.75 * alpha)));
                    FillEllipse(c, x + 81, y + 28, 6, 6, C(0xD9EFFC, (float)(0.85 * alpha)));
                    FillEllipse(c, x + 91, y + 31, 3.2, 3.2, C(0xE4F4FF, (float)(0.85 * alpha)));
                }
                // 卡片右上角一颗小星芒
                Sparkle(c, x + cardW - 18, y + 14, 2.2 + 0.6 * Math.Sin(w.Time * 2.2 + i), w.Time * 0.3, C(0xE9BC6B, (float)(0.62 * alpha)));
            }
            ClearToastCache(live);
        }

        private void ClearToastCache(HashSet<ToastNote> live)
        {
            List<ToastNote> stale = null;
            foreach (KeyValuePair<ToastNote, ToastSprite> kv in toastCache)
            {
                if (live != null && live.Contains(kv.Key)) continue;
                if (stale == null) stale = new List<ToastNote>();
                stale.Add(kv.Key);
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++)
            {
                ToastSprite sp = toastCache[stale[i]];
                if (sp != null) sp.Dispose();
                toastCache.Remove(stale[i]);
            }
        }

        private void DrawToastIcon(D2D1.DeviceContext c, int icon, double x, double y, float a)
        {
            switch (((icon % 4) + 4) % 4)
            {
                case 0: // 一片小雪花
                    for (int k = 0; k < 3; k++)
                    {
                        double ang = k * Math.PI / 3 + 0.26;
                        double dx = Math.Cos(ang) * 8.5, dy = Math.Sin(ang) * 8.5;
                        Line(c, x - dx, y - dy, x + dx, y + dy, 1.8, C(0xFFFFFF, a * 0.97f));
                    }
                    FillEllipse(c, x, y, 2.4, 2.4, C(0xFFFFFF, a));
                    break;
                case 1: // 迷你雪人
                    FillEllipse(c, x, y + 4.5, 6.2, 5.6, C(0xFFFFFF, a));
                    FillEllipse(c, x, y - 3.5, 4.5, 4.2, C(0xFFFFFF, a));
                    FillEllipse(c, x - 1.5, y - 4.3, 0.75, 0.8, C(0x4C5B68, a));
                    FillEllipse(c, x + 1.5, y - 4.3, 0.75, 0.8, C(0x4C5B68, a));
                    Poly(c, C(0xF09A42, a), x, y - 2.8, x + 4.2, y - 2.1, x, y - 1.4);
                    FillEllipse(c, x, y - 8.0, 3.4, 2.1, C(0xF25C68, a));
                    FillEllipse(c, x, y - 6.9, 4.4, 1.3, C(0xFFFFFF, a));
                    FillEllipse(c, x, y + 1.8, 1.15, 1.15, C(0x4C5B68, a));
                    FillEllipse(c, x, y + 5.2, 1.1, 1.1, C(0x4C5B68, a));
                    break;
                case 2: // 小礼物
                    RRect(c, x - 6.5, y - 3.0, 13.0, 10.5, 2.2, C(0xFFF4DA, a));
                    RRect(c, x - 7.5, y - 5.6, 15.0, 3.8, 1.6, C(0xFFE8BE, a));
                    RRect(c, x - 1.6, y - 5.6, 3.2, 13.2, 1.0, C(0xE86770, a));
                    RRect(c, x - 7.0, y + 0.2, 14.0, 2.9, 1.0, C(0xE86770, a));
                    FillEllipse(c, x - 3.1, y - 7.0, 3.2, 2.2, C(0xE86770, a));
                    FillEllipse(c, x + 3.1, y - 7.0, 3.2, 2.2, C(0xE86770, a));
                    FillEllipse(c, x, y - 6.6, 1.6, 1.6, C(0xFFD788, a));
                    break;
                default: // 大星星
                    Star(c, x, y, 9.2, 4.3, 5, -0.12, C(0xFFF7DB, a));
                    Star(c, x, y, 5.3, 2.4, 5, -0.12, C(0xFFF0B0, a));
                    FillEllipse(c, x - 1.3, y - 1.5, 1.3, 1.3, C(0xFFFFFF, a));
                    break;
            }
        }

        public void Dispose()
        {
            foreach (KeyValuePair<ToastNote, ToastSprite> kv in toastCache) if (kv.Value != null) kv.Value.Dispose();
            toastCache.Clear();
            foreach (D2D1.PathGeometry g in starGeos.Values) g.Dispose();
            starGeos.Clear();
            foreach (D2D1.PathGeometry g in polyGeos.Values) g.Dispose();
            polyGeos.Clear();
            if (heartGeo != null) { heartGeo.Dispose(); heartGeo = null; }
            DisposeTreeSprites();
            if (footprintLayer != null) { try { footprintLayer.Dispose(); } catch { } footprintLayer = null; }
            if (garlandSwagLayer != null) { try { garlandSwagLayer.Dispose(); } catch { } garlandSwagLayer = null; }
            if (cabinStaticLayer != null) { try { cabinStaticLayer.Dispose(); } catch { } cabinStaticLayer = null; }
            if (cabinTitleBmp != null) { try { cabinTitleBmp.Dispose(); } catch { } cabinTitleBmp = null; }
            if (cabinSubBmp != null) { try { cabinSubBmp.Dispose(); } catch { } cabinSubBmp = null; }
            if (treeGeos != null)
            {
                for (int t = 0; t < 4; t++)
                    for (int k = 0; k < 4; k++)
                        if (treeGeos[t, k] != null) treeGeos[t, k].Dispose();
                treeGeos = null;
            }
        }
    }
}

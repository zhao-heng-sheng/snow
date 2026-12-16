using System;
using SharpDX;
using SharpDX.Direct2D1;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;
using Gdi = System.Drawing;

namespace SnowEffect
{
    public sealed partial class FestiveRenderer
    {
        private D2D1.Bitmap1 cabinTitleBmp;
        private D2D1.Bitmap1 cabinSubBmp;
        private D2D1.Bitmap1 cabinStaticLayer;
        private int cabinTW, cabinTH, cabinSW, cabinSH;
        private int cabinLayerWidth = -1, cabinLayerHeight = -1;
        private bool cabinCaptionTried;
        private bool cabinStaticFailed;

        private static double CabinHash(int i)
        {
            double v = Math.Sin(i * 127.1 + 311.7) * 43758.5453;
            return v - Math.Floor(v);
        }

        private void CabinPine(D2D1.DeviceContext c, double x, double baseY, double h, uint body, uint light)
        {
            RRect(c, x - h * 0.035, baseY - h * 0.18, h * 0.07, h * 0.20, h * 0.02, C(0x273842));
            for (int layer = 0; layer < 4; layer++)
            {
                double top = baseY - h + layer * h * 0.175;
                double bottom = top + h * 0.38;
                double half = h * (0.135 + layer * 0.060);
                Poly(c, C(layer % 2 == 0 ? body : light), x, top, x + half, bottom, x - half, bottom);
                // 枝尖上的一小片积雪，把远处松林和夜色区分开。
                Poly(c, C(0xD8ECFA, layer == 0 ? 0.86f : 0.62f),
                    x, top + h * 0.006, x + half * 0.66, top + h * 0.125, x + half * 0.34, top + h * 0.112,
                    x + half * 0.08, top + h * 0.088, x - half * 0.22, top + h * 0.112, x - half * 0.58, top + h * 0.135);
            }
        }

        /// <summary>
        /// 屏保的月夜、松林、木屋、雪地完全不随时间变化。首次启用时把整套矢量画面烘焙为
        /// 一张透明层；之后每个刷新只拷贝这张层，再叠加数量很少的星、炊烟和雪点。
        /// 必须在目标上下文尚未 BeginDraw 时调用。
        /// </summary>
        public void PrepareCabinResources()
        {
            int width = Math.Max(1, (int)Math.Ceiling(w.Width));
            int height = Math.Max(1, (int)Math.Ceiling(w.Height));
            if (cabinStaticLayer != null && cabinLayerWidth == width && cabinLayerHeight == height) return;
            if (cabinStaticFailed) return;
            D2D1.DeviceContext ctx = gpu.Context;
            D2D1.Bitmap1 next = null;
            D2D1.Image previousTarget = null;
            RawMatrix3x2 previousTransform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
            bool havePrevious = false;
            bool drawing = false;
            try
            {
                D2D1.BitmapProperties1 props = new D2D1.BitmapProperties1();
                props.PixelFormat = new D2D1.PixelFormat(SharpDX.DXGI.Format.B8G8R8A8_UNorm, D2D1.AlphaMode.Premultiplied);
                props.DpiX = 96;
                props.DpiY = 96;
                props.BitmapOptions = D2D1.BitmapOptions.Target;
                next = new D2D1.Bitmap1(ctx, new SharpDX.Size2(width, height), props);
                previousTarget = ctx.Target;
                previousTransform = ctx.Transform;
                havePrevious = true;
                ctx.Target = next;
                ctx.BeginDraw();
                drawing = true;
                ctx.Clear(null);
                ctx.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
                DrawCabinStatic(ctx);
                ctx.EndDraw();
                drawing = false;
                ctx.Target = previousTarget;
                ctx.Transform = previousTransform;
                if (cabinStaticLayer != null) { try { cabinStaticLayer.Dispose(); } catch { } }
                cabinStaticLayer = next;
                next = null;
                cabinLayerWidth = width;
                cabinLayerHeight = height;
            }
            catch (Exception ex)
            {
                DebugLog.WriteAlways("festive cabin layer unavailable, using vector: " + ex.GetType().Name + " " + ex.Message);
                cabinStaticFailed = true;
                if (next != null) { try { next.Dispose(); } catch { } }
            }
            finally
            {
                if (havePrevious)
                {
                    if (drawing) { try { ctx.EndDraw(); } catch { } }
                    try { ctx.Target = previousTarget; ctx.Transform = previousTransform; } catch { }
                }
                br.Opacity = 1f;
                br.Color = new Color4(GpuContext.SnowColorR, GpuContext.SnowColorG, GpuContext.SnowColorB, 1f);
            }
        }

        /// <summary>静态木屋夜景：只绘制与时间无关的轮廓、材质、雪地和炉火映照。</summary>
        private void DrawCabinStatic(D2D1.DeviceContext c)
        {
            // 深夜蓝的薄纱把桌面轻轻压暗，仍隐约保留页面轮廓。
            SetColor(C(0x071322, 0.87f));
            c.FillRectangle(new RawRectangleF(0f, 0f, (float)w.Width, (float)w.Height), br);
            FillEllipse(c, w.Width * 0.5, w.Height * 0.46, w.Width * 0.48, w.Height * 0.56, C(0x153A54, 0.24f));

            double k = Math.Min(w.Width / 1100.0, w.Height / 720.0);
            if (k < 0.48) k = 0.48;
            if (k > 1.9) k = 1.9;
            RawMatrix3x2 old = SetLocal(c, w.Width * 0.5, w.Height * 0.5, k, k, 0);
            try
            {
                // ---------- 又大又暖的月亮
                FillEllipse(c, 336, -168, 128, 128, C(0xFFF0C8, 0.035f));
                FillEllipse(c, 336, -168, 89, 89, C(0xFFF3D4, 0.07f));
                FillEllipse(c, 336, -168, 58, 58, C(0xFFF4D5, 0.98f));
                FillEllipse(c, 318, -181, 13, 10, C(0xE9D5AA, 0.40f));
                FillEllipse(c, 350, -149, 19, 14, C(0xE9D5AA, 0.32f));
                FillEllipse(c, 351, -189, 8, 7, C(0xE9D5AA, 0.28f));
                FillEllipse(c, 314, -151, 5, 4, C(0xE9D5AA, 0.32f));

                // ---------- 远处雪岭与松林
                FillEllipse(c, -170, 270, 690, 132, C(0x13394F, 0.96f));
                FillEllipse(c, 250, 263, 590, 118, C(0x1A465C, 0.94f));
                CabinPine(c, -289, 229, 158, 0x123848, 0x194B58);
                CabinPine(c, -356, 220, 108, 0x103342, 0x174451);
                CabinPine(c, 302, 225, 173, 0x123848, 0x194B58);
                CabinPine(c, 378, 224, 112, 0x103342, 0x174451);
                CabinPine(c, 246, 220, 88, 0x153F50, 0x1D505C);
                FillEllipse(c, -145, 282, 690, 118, C(0xBBD9EC, 0.98f));
                FillEllipse(c, 174, 318, 760, 133, C(0xE1F0FA, 1f));
                FillEllipse(c, -360, 286, 330, 62, C(0xD1E7F5, 0.76f));

                // ---------- 烟囱
                RRect(c, 69, -165, 36, 84, 3, C(0x70473D));
                RRect(c, 65, -172, 44, 12, 2.2, C(0x8E5D50));
                RRect(c, 95, -161, 5, 78, 1.6, C(0x553832, 0.58f));
                FillEllipse(c, 86, -172, 27, 8, C(0xF2F8FF, 0.98f));

                // ---------- 原木小屋
                FillEllipse(c, -8, 155, 224, 25, C(0x102B3C, 0.30f));
                RRect(c, -166, -17, 314, 166, 9, C(0x3C2728));
                uint[] logs = { 0xA76547, 0x9B5B40, 0xB06D4C, 0xA25E42, 0x9D5A40, 0xA86345 };
                for (int row = 0; row < 6; row++)
                {
                    double y = -10 + row * 25.5;
                    RRect(c, -160, y, 300, 23.5, 8, C(logs[row]));
                    RRect(c, -152, y + 2.0, 282, 3.0, 1.5, C(0xFFD1A0, row % 2 == 0 ? 0.13f : 0.085f));
                    FillEllipse(c, -160, y + 12, 9.0, 11.0, C(0xC68A60));
                    FillEllipse(c, -160, y + 12, 4.6, 6.5, C(0x7F4A35, 0.75f));
                }

                // 两扇透出橘色炉火的窗。
                double[] wxs = { -99, 73 };
                for (int wi = 0; wi < wxs.Length; wi++)
                {
                    double wx = wxs[wi];
                    FillEllipse(c, wx, 47, 65, 58, C(0xFFD37A, 0.055f));
                    FillEllipse(c, wx, 47, 47, 44, C(0xFFE39A, 0.095f));
                    RRect(c, wx - 36, 13, 72, 67, 7, C(0x4D2E29));
                    RRect(c, wx - 31, 18, 62, 57, 4, C(0xFFDF8D));
                    RRect(c, wx - 29, 20, 58, 25, 3, C(0xFFF3BD, 0.82f));
                    FillEllipse(c, wx - 24, 29, 9.5, 15.5, C(0xD97466, 0.94f));
                    FillEllipse(c, wx + 24, 29, 9.5, 15.5, C(0xD97466, 0.94f));
                    RRect(c, wx - 2.2, 18, 4.4, 57, 1.0, C(0x5B362D));
                    RRect(c, wx - 31, 44.5, 62, 4.0, 1.2, C(0x5B362D));
                    RRect(c, wx - 40, 76, 80, 8.5, 4, C(0xF2F8FF, 0.98f));
                    RRect(c, wx - 38, 76, 78, 3.4, 1.6, C(0xFFFFFF, 0.85f));
                    RRect(c, wx - 17, 61, 7, 10, 2, C(0xFFF9E0, 0.96f));
                    FillEllipse(c, wx - 13.5, 58, 4.0, 6.0, C(0xFFB552, 0.90f));
                    FillEllipse(c, wx - 13.5, 59.5, 1.5, 2.8, C(0xFFFFFF, 0.95f));
                    RRect(c, wx + 11, 62, 12, 9, 2, C(0x8A533B));
                    FillEllipse(c, wx + 17, 59, 7.5, 5.0, C(0x3D8C6A));
                    FillEllipse(c, wx + 13, 57.5, 4.8, 3.8, C(0x54A982));
                }

                // 木门、花环和金色门把。
                RRect(c, -51, 47, 72, 98, 25, C(0x352423));
                RRect(c, -46, 52, 62, 93, 22, C(0x994D37));
                RRect(c, -39, 60, 48, 74, 19, C(0xAB5D42));
                RRect(c, -35, 100, 40, 25, 5, C(0x843F2F, 0.85f));
                RRect(c, -35, 70, 40, 23, 5, C(0x843F2F, 0.85f));
                StrokeEllipse(c, -15, 82.5, 15.5, 16.5, 6.2, C(0x1E604C));
                StrokeEllipse(c, -16.5, 80.5, 12.5, 13.5, 2.0, C(0x4BA07A, 0.92f));
                FillEllipse(c, -24, 76, 2.8, 2.8, C(0xF16D76));
                FillEllipse(c, -8, 74.5, 2.7, 2.7, C(0xFF8A8F));
                FillEllipse(c, -18, 92, 2.8, 2.8, C(0xF16D76));
                FillEllipse(c, -6, 85, 2.4, 2.4, C(0xFFC45E));
                FillEllipse(c, -15, 82.5, 4.2, 4.2, C(0xFFD36B));
                FillEllipse(c, -16, 81.5, 1.4, 1.4, C(0xFFF7D6));
                FillEllipse(c, 8, 103, 4.0, 4.5, C(0x5B3427));
                FillEllipse(c, 7.2, 101.8, 3.2, 3.6, C(0xFFD881));
                FillEllipse(c, 6.1, 100.5, 1.1, 1.2, C(0xFFFFEFC0));
                FillEllipse(c, -15, 147, 55, 10, C(0xEDF7FF, 0.98f));

                // ---------- 厚雪屋顶：檐口、冷蓝雪影、奶油白雪面与波浪形边缘
                Poly(c, C(0x291C24), -8, -148, 188, -5, -203, -5);
                RRect(c, -202, -13, 392, 15, 6, C(0x34232A));
                double[] roofShadow = {
                    -8, -161, 61, -103, 191, -4, 171, 0, 150, -16, 128, -4, 108, -23, 84, -9,
                    62, -26, 38, -13, 12, -29, -12, -13, -34, -31, -60, -11, -86, -25, -112, -5,
                    -136, -21, -160, -3, -180, -15, -204, -2, -122, -77
                };
                Poly(c, C(0x8BBBD8, 0.92f), roofShadow);
                double[] roofSnow = {
                    -8, -166, 63, -108, 188, -12, 169, -9, 149, -25, 127, -13, 107, -32, 83, -18,
                    61, -35, 37, -22, 11, -38, -13, -22, -35, -40, -61, -20, -87, -34, -113, -14,
                    -137, -30, -161, -12, -181, -24, -201, -11, -123, -84
                };
                Poly(c, C(0xF4FAFF, 0.99f), roofSnow);
                Poly(c, C(0xFFFFFF, 0.78f), -8, -165, 63, -109, 120, -75, 67, -119, 20, -145, -30, -148, -124, -84);
                for (int i = 0; i < 12; i++)
                {
                    double ix = -170 + i * 29.5;
                    double iy = -17 - 7 * Math.Abs(Math.Sin(i * 1.31 + 0.5));
                    double ih = 6 + 7 * CabinHash(i + 711);
                    Poly(c, C(i % 3 == 0 ? 0xF4FCFF : 0xCDEAF9, 0.88f), ix - 2.1, iy, ix + 2.1, iy, ix + 0.2, iy + ih);
                }

                // 炉火映在屋前雪地上的一小片暖色。
                FillEllipse(c, -15, 158, 137, 20, C(0xFFD079, 0.075f));
                FillEllipse(c, -110, 156, 50, 12, C(0xFFD17D, 0.085f));
                FillEllipse(c, 65, 156, 50, 12, C(0xFFD17D, 0.085f));

                // ---------- 前景积雪与小脚印
                FillEllipse(c, -71, 171, 202, 38, C(0xD5ECFA, 0.985f));
                FillEllipse(c, 105, 170, 150, 33, C(0xDDF0FB, 0.985f));
                FillEllipse(c, -132, 187, 152, 31, C(0xF0F9FF, 0.97f));
                FillEllipse(c, 42, 188, 120, 22, C(0xEEF8FF, 0.94f));
                for (int i = 0; i < 8; i++)
                {
                    double tt = i / 7.0;
                    double fx = -21 + tt * 22 + Math.Sin(i * 1.4) * 5.0;
                    double fy = 161 + tt * 81;
                    FillEllipse(c, fx + (i % 2 == 0 ? -4.5 : 4.5), fy, 4.2 - tt * 1.0, 2.1 - tt * 0.35, C(0x7198B6, 0.32 - tt * 0.10));
                }
            }
            finally
            {
                c.Transform = old;
            }
        }

        /// <summary>屏保的实时层：拷贝烘焙夜景，再画闪烁的星、炊烟、窗内炉光与飘雪。</summary>
        private void DrawCabinLive(D2D1.DeviceContext c)
        {
            double t = w.Time;
            RawMatrix3x2 screenTransform = c.Transform;
            if (cabinStaticLayer != null && cabinLayerWidth == (int)Math.Ceiling(w.Width) && cabinLayerHeight == (int)Math.Ceiling(w.Height))
            {
                c.Transform = new RawMatrix3x2(1f, 0f, 0f, 1f, 0f, 0f);
                c.DrawBitmap(cabinStaticLayer, new RawRectangleF(0f, 0f, (float)w.Width, (float)w.Height), 1f, D2D1.BitmapInterpolationMode.Linear);
                c.Transform = screenTransform;
            }
            else
            {
                DrawCabinStatic(c);
            }

            double k = Math.Min(w.Width / 1100.0, w.Height / 720.0);
            if (k < 0.48) k = 0.48;
            if (k > 1.9) k = 1.9;
            RawMatrix3x2 old = SetLocal(c, w.Width * 0.5, w.Height * 0.5, k, k, 0);
            try
            {
                for (int i = 0; i < 38; i++)
                {
                    double sx = CabinHash(i + 1) * 1240.0 - 620.0;
                    double sy = CabinHash(i + 201) * 286.0 - 314.0;
                    if ((sx - 336) * (sx - 336) + (sy + 168) * (sy + 168) < 82 * 82) continue;
                    double phase = t * (0.45 + CabinHash(i + 401) * 1.15) + i * 1.7;
                    double a = 0.32 + 0.50 * (0.5 + 0.5 * Math.Sin(phase));
                    double sr = 0.9 + CabinHash(i + 601) * 1.7;
                    if (i % 6 == 0)
                        Star(c, sx, sy, sr * 2.4, sr * 0.55, 4, 0.2 + 0.15 * Math.Sin(phase * 0.4), C(0xFFF3D5, (float)(a * 1.12)));
                    else
                        FillEllipse(c, sx, sy, sr, sr, C(i % 3 == 0 ? 0xFFF1CE : 0xE1F0FF, (float)a));
                }

                for (int i = 0; i < 6; i++)
                {
                    double p = (t * 0.075 + i / 6.0) % 1.0;
                    double px = 86 + p * 34 + Math.Sin(t * 0.8 + i * 1.9) * (6 + p * 12);
                    double py = -174 - p * 112;
                    double rr = 8 + p * 24;
                    double a = (1 - p) * 0.19;
                    FillEllipse(c, px - rr * 0.24, py - rr * 0.18, rr * 0.97, rr * 0.90, C(0xF5FAFF, (float)(a * 0.84)));
                }

                // 窗里炉光轻轻呼吸，只叠两片很淡的暖色；窗户和轮廓本身已烘焙在静态层。
                double pulse = 0.5 + 0.5 * Math.Sin(t * 1.3);
                FillEllipse(c, -99, 47, 47, 44, C(0xFFE39A, (float)(0.025 + 0.035 * pulse)));
                FillEllipse(c, 73, 47, 47, 44, C(0xFFE39A, (float)(0.025 + 0.035 * pulse)));

                for (int i = 0; i < 34; i++)
                {
                    double speed = 16 + CabinHash(i + 801) * 23;
                    double yy = ((CabinHash(i + 901) * 760 + t * speed) % 760) - 366;
                    double xx = (CabinHash(i + 1001) * 1240 - 620) + Math.Sin(t * (0.55 + CabinHash(i + 1101)) + i * 0.8) * (12 + CabinHash(i + 1201) * 15);
                    double rr = 1.1 + CabinHash(i + 1301) * 2.7;
                    double aa = 0.42 + 0.38 * CabinHash(i + 1401) + 0.12 * Math.Sin(t * 1.8 + i);
                    FillEllipse(c, xx, yy, rr, rr, C(0xF3FAFF, (float)aa));
                }
            }
            finally
            {
                c.Transform = old;
            }

            if (!cabinCaptionTried)
            {
                cabinCaptionTried = true;
                try
                {
                    cabinTitleBmp = MakeTextBitmap(gpu, "雪夜木屋 · 晚安", 29f, Gdi.FontStyle.Bold, 0xFFF1D0, out cabinTW, out cabinTH);
                    cabinSubBmp = MakeTextBitmap(gpu, "木屋里亮着灯。动一下鼠标或按任意键，回到雪夜童话。", 14.5f, Gdi.FontStyle.Regular, 0xE0D9CC, out cabinSW, out cabinSH);
                }
                catch (Exception ex)
                {
                    DebugLog.Write("festive cabin caption unavailable: " + ex.GetType().Name + " " + ex.Message);
                }
            }
            double top = Math.Max(24.0, w.Height * 0.060);
            if (cabinTitleBmp != null)
            {
                float tx = (float)((w.Width - cabinTW) * 0.5);
                FillEllipse(c, w.Width * 0.5, top + cabinTH * 0.52, cabinTW * 0.62 + 24, cabinTH * 0.88, C(0x06111F, 0.22f));
                c.DrawBitmap(cabinTitleBmp, new RawRectangleF(tx, (float)top, tx + cabinTW, (float)top + cabinTH), 1f, D2D1.BitmapInterpolationMode.Linear);
            }
            if (cabinSubBmp != null)
            {
                double subTop = top + Math.Max(40.0, cabinTH + 10.0);
                float sx = (float)((w.Width - cabinSW) * 0.5);
                c.DrawBitmap(cabinSubBmp, new RawRectangleF(sx, (float)subTop, sx + cabinSW, (float)subTop + cabinSH), 1f, D2D1.BitmapInterpolationMode.Linear);
            }
        }

        /// <summary>屏保入口：只在空闲阈值到达后由 Draw 分派进来；输入恢复后原场景立即继续。</summary>
        private void DrawCabinScreenSaver(D2D1.DeviceContext c)
        {
            DrawCabinLive(c);
        }
    }
}

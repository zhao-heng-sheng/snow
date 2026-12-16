using System;
using SharpDX;
using SharpDX.Direct2D1;
using SharpDX.Mathematics.Interop;
using D2D1 = SharpDX.Direct2D1;

namespace SnowEffect
{
    public sealed partial class FestiveRenderer
    {
        // ============================================================ six little snow buddies
        private void Capsule(D2D1.DeviceContext c, double x1, double y1, double x2, double y2, double width, Color4 col)
        {
            Line(c, x1, y1, x2, y2, width, col);
            FillEllipse(c, x1, y1, width * 0.5, width * 0.5, col);
            FillEllipse(c, x2, y2, width * 0.5, width * 0.5, col);
        }

        private void DrawBuddies(D2D1.DeviceContext c)
        {
            if (!w.Settings.BuddiesEnabled) return;
            for (int i = 0; i < w.Buddies.Count; i++) DrawBuddy(c, w.Buddies[i]);
        }

        private void DrawBuddy(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            double s = b.Scale;
            double hop = 0;
            if (b.State == 0 || b.State == 1 || b.State == 2) hop = Math.Sin(Math.Max(0, Math.Min(1, b.Hop)) * Math.PI) * 7.0;
            if (b.State == 9) hop = Math.Abs(Math.Sin(t * 7.5 + b.Id)) * 4.4;
            double rot = b.BodyLean;
            if (b.State == 3)
            {
                rot += Math.Sin(t * 14 + b.Id) * 0.075;
            }
            if (b.ReactionTimer > 0)
            {
                double rr = Math.Min(1.0, b.ReactionTimer / 0.35);
                if (b.ReactionKind == 1) rot += Math.Sin(t * 22 + b.Id) * 0.12 * rr;
                else if (b.ReactionKind == 3) hop += Math.Abs(Math.Sin(t * 19 + b.Id)) * 4.0 * rr;
                else if (b.ReactionKind == 4) rot += Math.Sin(t * 17 + b.Id) * 0.065 * rr;
                if (b.State != 4 && b.State != 3 && b.ReactionKind != 3) hop += Math.Abs(Math.Sin(t * 13 + b.Id)) * 2.3 * rr;
            }
            double walkBob = b.State == 0 ? Math.Abs(Math.Sin(b.WalkPhase)) * 1.6 : 0;
            double squash = b.LandingSquash;
            double sx = s * b.Facing * (1 + squash * 0.13);
            double sy = s * (1 - squash * 0.15);

            if (b.State == 0 || b.State == 1 || b.State == 2)
            {
                double surf = w.GroundSurfaceY(b.X);
                double shadowScale = Math.Max(0.45, 1 - hop / 16.0);
                FillEllipse(c, b.X + 1, surf + 1.0, 15.8 * s * shadowScale, 4.5 * s * shadowScale, C(0x294F68, 0.19f));
                FillEllipse(c, b.X - 1, surf + 0.3, 10.0 * s * shadowScale, 2.5 * s * shadowScale, C(0x233B4D, 0.11f));
            }

            RawMatrix3x2 old = SetLocal(c, b.X, b.Y - hop - walkBob, sx, sy, rot);
            if (b.State == 4 && b.Parachute && b.ParachuteOpen > 0.035) DrawBuddyParachute(c, b);
            if (b.Kind == 0) DrawPuppy(c, b);
            else if (b.Kind == 1) DrawPenguin(c, b);
            else if (b.Kind == 2) DrawLittleReindeer(c, b);
            else if (b.Kind == 3) DrawGingerbread(c, b);
            else if (b.Kind == 4) DrawPolarBear(c, b);
            else DrawElf(c, b);
            c.Transform = old;
        }

        private void DrawBuddyParachute(D2D1.DeviceContext c, SnowBuddy b)
        {
            double o = Math.Max(0, Math.Min(1, b.ParachuteOpen));
            double sway = Math.Sin(w.Time * 2.15 + b.Id) * 2.8;
            double py = -78.0 - (1 - o) * 26.0;
            double px = sway;
            // 细绳从伞面边缘系到肩膀
            Line(c, px - 21 * o, py + 8 * o, -10.0, -23.0, 0.85, C(0x9A7B65, 0.68f));
            Line(c, px - 8 * o, py + 13 * o, -5.0, -23.0, 0.85, C(0x9A7B65, 0.68f));
            Line(c, px + 8 * o, py + 13 * o, 5.0, -23.0, 0.85, C(0x9A7B65, 0.68f));
            Line(c, px + 21 * o, py + 8 * o, 10.0, -23.0, 0.85, C(0x9A7B65, 0.68f));
            // 红白条纹的圆滚滚降落伞
            FillEllipse(c, px, py + 1.5, 24.0 * o, 15.8 * o, C(0xA76059, 0.28f));
            FillEllipse(c, px, py, 24.0 * o, 15.5 * o, C(0xEA5A68, 0.97f));
            FillEllipse(c, px - 10.0 * o, py - 0.4 * o, 4.2 * o, 14.6 * o, C(0xFFE6A6, 0.98f));
            FillEllipse(c, px + 10.0 * o, py - 0.4 * o, 4.2 * o, 14.6 * o, C(0xFFE6A6, 0.98f));
            FillEllipse(c, px, py - 0.8 * o, 6.3 * o, 14.6 * o, C(0xFFF7E4, 0.98f));
            FillEllipse(c, px - 8.0 * o, py - 6.8 * o, 8.5 * o, 3.2 * o, C(0xFFFFFF, 0.25f));
            // 伞面下缘三颗垂着的小绒球
            FillEllipse(c, px - 16 * o, py + 12.5 * o, 2.3 * o, 2.3 * o, C(0xFFE6A6, 0.95f));
            FillEllipse(c, px, py + 15.5 * o, 2.3 * o, 2.3 * o, C(0xFFF7E4, 0.95f));
            FillEllipse(c, px + 16 * o, py + 12.5 * o, 2.3 * o, 2.3 * o, C(0xFFE6A6, 0.95f));
            Sparkle(c, px + 25 * o, py - 8 * o, 2.2 * o, w.Time * 0.4, C(0xFFF4D0, 0.78f));
        }

        // ------------------------------------------------------------ 0 golden puppy
        private void DrawPuppy(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            double wag = Math.Sin(t * (b.ReactionTimer > 0 ? 17 : 8.5) + b.Id) * (b.ReactionTimer > 0 ? 5.2 : 2.8);
            // 摇来摇去的尾巴
            Capsule(c, -11.5, -12.5, -19.5, -18.0 + wag * 0.5, 8.0, C(0xCF965D));
            Capsule(c, -19.5, -18.0 + wag * 0.5, -24.8, -25.0 + wag, 6.2, C(0xD9A066));
            FillEllipse(c, -25.5, -26.0 + wag, 3.0, 3.6, C(0xF2D09E));
            // 身体、肚皮和小短腿
            FillEllipse(c, 0, -12.5, 14.3, 12.3, C(0xD49A60));
            FillEllipse(c, 3.8, -11.5, 9.0, 9.8, C(0xF4D5A2));
            FillEllipse(c, -7.0, -8.0, 7.6, 7.0, C(0xC48A55, 0.55f));
            FillEllipse(c, -8.5, -3.0, 5.6, 4.2, C(0xF1CD98));
            FillEllipse(c, 6.5, -3.0, 5.6, 4.2, C(0xF8DCAE));
            FillEllipse(c, -8.5, -1.6, 5.0, 2.6, C(0xFFEBCD, 0.92f));
            FillEllipse(c, 6.5, -1.6, 5.0, 2.6, C(0xFFF0D8, 0.95f));
            // 小爪印一样的脚趾缝
            Line(c, -10.2, -0.8, -10.2, -2.0, 0.9, C(0xB98558, 0.72f));
            Line(c, -7.1, -0.8, -7.1, -2.0, 0.9, C(0xB98558, 0.72f));
            Line(c, 5.3, -0.8, 5.3, -2.0, 0.9, C(0xB98558, 0.65f));
            Line(c, 8.2, -0.8, 8.2, -2.0, 0.9, C(0xB98558, 0.65f));
            // 垂垂的大耳朵
            FillEllipse(c, -12.2, -27.6 + wag * 0.16, 6.8, 11.6, C(0x9B6748));
            FillEllipse(c, -13.2, -27.0 + wag * 0.16, 3.9, 8.5, C(0xC8956C, 0.74f));
            FillEllipse(c, 13.4, -27.5 - wag * 0.13, 6.3, 11.0, C(0x9B6748));
            FillEllipse(c, 14.2, -27.0 - wag * 0.13, 3.5, 8.1, C(0xC8956C, 0.68f));
            // 圆脑袋和软乎乎的嘴筒
            FillEllipse(c, 1.0, -29.0, 15.0, 13.0, C(0xDDA66B));
            FillEllipse(c, -3.5, -33.8, 8.2, 4.6, C(0xF2C78F, 0.60f));
            FillEllipse(c, 7.2, -24.8, 10.2, 7.6, C(0xFFF0D4));
            FillEllipse(c, 13.3, -26.0, 3.6, 2.7, C(0x4A332F));
            FillEllipse(c, 12.4, -26.9, 1.1, 0.7, C(0xFFFFFF, 0.56f));
            Line(c, 13.0, -23.6, 13.0, -22.2, 1.15, C(0x6A473B, 0.92f));
            Line(c, 13.0, -22.2, 10.6, -21.3, 1.05, C(0x6A473B, 0.88f));
            Line(c, 13.0, -22.2, 15.4, -21.4, 1.05, C(0x6A473B, 0.88f));
            FillEllipse(c, 14.8, -21.8, 1.8, 1.4, C(0xFF8F98, 0.55f));
            // 亮晶晶的眼睛
            bool happy = b.ReactionTimer > 0 && (b.ReactionKind == 0 || b.ReactionKind == 2 || b.ReactionKind == 5);
            if (happy)
            {
                StrokeEllipse(c, 1.5, -31.0, 2.2, 2.2, 1.35, C(0x3C2A29, 0.95f));
                StrokeEllipse(c, 11.0, -31.2, 2.1, 2.1, 1.35, C(0x3C2A29, 0.95f));
            }
            else
            {
                FillEllipse(c, 1.5, -31.2, 2.45, 2.7, C(0x3A2A29));
                FillEllipse(c, 11.0, -31.4, 2.35, 2.6, C(0x3A2A29));
                FillEllipse(c, 0.8, -32.1, 0.78, 0.78, C(0xFFFFFF, 0.96f));
                FillEllipse(c, 10.3, -32.3, 0.76, 0.76, C(0xFFFFFF, 0.96f));
            }
            FillEllipse(c, -3.0, -25.8, 3.2, 1.9, C(0xFF9BA6, 0.44f));
            FillEllipse(c, 15.2, -26.0, 2.8, 1.65, C(0xFF9BA6, 0.40f));
            // 红项圈与小金铃
            RRect(c, -10.3, -20.9, 22.2, 4.3, 2.1, C(0xDE5361, 0.98f));
            RRect(c, -9.5, -20.6, 19.8, 1.2, 0.6, C(0xFF9296, 0.55f));
            FillEllipse(c, 3.0, -16.6, 3.5, 3.5, C(0xF7CA61));
            FillEllipse(c, 2.3, -17.2, 1.0, 1.0, C(0xFFFFFF, 0.84f));
            Line(c, 3.0, -15.8, 3.0, -14.5, 1.0, C(0xA97B3F, 0.80f));
            if (b.ThrowTimer > 0)
            {
                // 准备丢雪球时抬起的小爪子
                FillEllipse(c, 18.0, -25.5, 4.5, 5.3, C(0xF5D29E));
                FillEllipse(c, 18.6, -26.3, 2.1, 2.3, C(0xFFF6E4, 0.80f));
                FillEllipse(c, 18.0, -25.0, 1.45, 1.35, C(0xFF9BA6, 0.72f));
            }
        }

        // ------------------------------------------------------------ 1 little penguin
        private void DrawPenguin(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            double flap = Math.Sin(t * (b.ThrowTimer > 0 ? 18 : 3.2) + b.Id);
            // 两只小翅膀
            FillEllipse(c, -13.2, -17.5, 4.4, 10.6, C(0x2E405F));
            if (b.ThrowTimer > 0) FillEllipse(c, 16.2, -25.5, 4.3, 10.2, C(0x2E405F));
            else FillEllipse(c, 13.2 + flap * 1.2, -17.5, 4.4, 10.6, C(0x2E405F));
            // 两只橘子色小脚，走起路来左右摇摆
            double step = b.State == 0 ? Math.Sin(b.WalkPhase) * 2.3 : 0;
            FillEllipse(c, -6.3 - step * 0.35, -1.4, 5.6, 2.6, C(0xF5A548));
            FillEllipse(c, 6.3 + step * 0.35, -1.4, 5.6, 2.6, C(0xF6AC52));
            FillEllipse(c, -7.8 - step * 0.35, -1.0, 2.8, 1.25, C(0xFFD290, 0.57f));
            FillEllipse(c, 4.8 + step * 0.35, -1.0, 2.8, 1.25, C(0xFFD290, 0.57f));
            // 圆滚滚的海军蓝身体
            FillEllipse(c, 0, -16.8, 13.7, 17.0, C(0x3A4E72));
            FillEllipse(c, -4.2, -22.2, 6.0, 8.8, C(0x536C98, 0.46f));
            FillEllipse(c, 1.0, -12.0, 9.3, 13.2, C(0xE3F1F4, 0.98f));
            FillEllipse(c, 1.6, -11.0, 9.05, 12.4, C(0xF9FDFF, 0.99f));
            FillEllipse(c, 4.1, -6.2, 5.0, 5.0, C(0xD3E7F3, 0.58f));
            FillEllipse(c, 1.4, -11.0, 8.6, 11.9, C(0xF9FDFF, 0.99f));
            // 小脑瓜、白脸和张开的橘色小嘴
            FillEllipse(c, 0, -29.6, 12.2, 11.5, C(0x3A4E72));
            FillEllipse(c, -3.5, -30.2, 4.0, 3.0, C(0x58739D, 0.40f));
            FillEllipse(c, -4.1, -28.5, 5.6, 6.8, C(0xFFFFFF, 0.99f));
            FillEllipse(c, 4.2, -28.5, 5.6, 6.8, C(0xFFFFFF, 0.99f));
            FillEllipse(c, -3.7, -29.4, 1.95, 2.15, C(0x26303C));
            FillEllipse(c, 4.2, -29.4, 1.95, 2.15, C(0x26303C));
            FillEllipse(c, -4.25, -30.1, 0.66, 0.66, C(0xFFFFFF, 0.97f));
            FillEllipse(c, 3.65, -30.1, 0.66, 0.66, C(0xFFFFFF, 0.97f));
            double beak = b.ReactionTimer > 0 || b.ThrowTimer > 0 ? 1.15 : 1.0;
            FillEllipse(c, 6.9, -25.2, 4.4, 2.35 * beak, C(0xEFA044));
            FillEllipse(c, 6.3, -25.9, 1.8, 0.7, C(0xFFD58B, 0.70f));
            FillEllipse(c, -7.3, -25.3, 2.65, 1.55, C(0xFF93A7, 0.50f));
            FillEllipse(c, 9.5, -24.5, 2.1, 1.35, C(0xFF93A7, 0.43f));
            // 薄荷色条纹围巾，走起路来飘起来
            RRect(c, -11.7, -22.9, 23.0, 4.3, 2.1, C(0x78CBB2, 0.99f));
            RRect(c, -10.5, -22.45, 17.0, 1.1, 0.55, C(0xC1F3DF, 0.58f));
            RawMatrix3x2 oldTail = SetLocal(c, 0, 0, 1, 1, 0);
            // 直接在当前本地坐标中画一条被风轻轻吹起的围巾尾巴
            double tailSway = Math.Sin(t * 3.0 + b.Id) * 1.5;
            RRect(c, 7.2 + tailSway * 0.4, -20.3, 4.3, 9.2, 2.0, C(0x6BC2A8, 0.98f));
            RRect(c, 7.5 + tailSway * 0.4, -15.6, 3.7, 1.2, 0.6, C(0xD6FAEC, 0.80f));
            c.Transform = oldTail;
            RRect(c, 7.7 + tailSway, -12.8, 3.5, 4.3, 1.5, C(0x78CBB2, 0.94f));
            RRect(c, 7.7 + tailSway, -12.8, 3.5, 1.0, 0.5, C(0xD9FAEF, 0.85f));
            if (b.ThrowTimer > 0)
            {
                FillEllipse(c, 17.0, -34.0, 4.8, 4.8, C(0xFFFFFF, 0.98f));
                FillEllipse(c, 18.0, -35.0, 1.8, 1.8, C(0xFFFFFF, 0.72f));
            }
        }

        // ------------------------------------------------------------ 2 tiny reindeer with a very red nose
        private void DrawLittleReindeer(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            double bob = Math.Sin(t * 3.1 + b.Id) * 0.7;
            // 奶油色的小尾巴
            FillEllipse(c, -15.4, -14.8 + bob, 3.8, 3.9, C(0xF6E6D1));
            // 后腿、前腿：短短的四只小蹄子
            FillEllipse(c, -9.2, -2.8, 4.5, 4.2, C(0xA97856));
            FillEllipse(c, 1.3, -2.8, 4.5, 4.2, C(0xB4825E));
            FillEllipse(c, 8.7, -2.8, 4.5, 4.2, C(0xA97856));
            FillEllipse(c, -9.8, -0.9, 3.9, 1.9, C(0x624C44, 0.94f));
            FillEllipse(c, 0.7, -0.9, 3.9, 1.9, C(0x624C44, 0.94f));
            FillEllipse(c, 8.1, -0.9, 3.9, 1.9, C(0x624C44, 0.94f));
            // 身子和浅色软肚皮
            FillEllipse(c, 0, -13.2 + bob, 15.2, 11.3, C(0xB98764));
            FillEllipse(c, 1.3, -17.2 + bob, 9.0, 4.6, C(0xD6AA89, 0.50f));
            FillEllipse(c, 2.6, -11.2 + bob, 9.8, 7.0, C(0xEDCCAC, 0.95f));
            // 脖子和圆脑袋
            Capsule(c, 6.3, -18.8 + bob, 10.4, -28.6 + bob, 10.3, C(0xB98764));
            FillEllipse(c, 8.4, -23.8 + bob, 4.0, 6.0, C(0xD6A884, 0.55f));
            // 鹿角在头后面画
            uint horn = 0x7A5943;
            Line(c, 7.3, -37.7 + bob, 3.4, -48.2 + bob, 2.5, C(horn)); Line(c, 4.0, -46.5 + bob, -1.6, -44.8 + bob, 1.8, C(horn));
            Line(c, 5.2, -44.0 + bob, 8.0, -49.6 + bob, 1.8, C(horn)); Line(c, 3.4, -48.2 + bob, 1.0, -52.0 + bob, 1.8, C(horn));
            Line(c, 13.2, -37.8 + bob, 16.8, -47.3 + bob, 2.5, C(horn)); Line(c, 15.7, -45.0 + bob, 21.3, -46.0 + bob, 1.8, C(horn));
            Line(c, 14.6, -42.2 + bob, 11.1, -48.8 + bob, 1.8, C(horn)); Line(c, 16.8, -47.3 + bob, 19.2, -51.2 + bob, 1.8, C(horn));
            FillEllipse(c, 1.0, -52.0 + bob, 1.55, 1.55, C(0xE1C5A4)); FillEllipse(c, 8.0, -49.6 + bob, 1.45, 1.45, C(0xE1C5A4));
            FillEllipse(c, 19.2, -51.2 + bob, 1.55, 1.55, C(0xE1C5A4)); FillEllipse(c, 11.1, -48.8 + bob, 1.45, 1.45, C(0xE1C5A4));
            // 耳朵在两侧
            FillEllipse(c, 4.3, -37.5 + bob, 3.3, 6.2, C(0xAA7958));
            FillEllipse(c, 4.6, -37.4 + bob, 1.55, 3.6, C(0xE9B8AA, 0.78f));
            FillEllipse(c, 13.3, -38.3 + bob, 2.4, 4.6, C(0xA67555));
            FillEllipse(c, 0, -29.5 + bob, 11.4, 10.3, C(0xC08F6C));
            FillEllipse(c, 8.6, -33.0 + bob, 5.8, 3.1, C(0xDEB393, 0.52f));
            FillEllipse(c, 12.5, -34.1 + bob, 3.1, 1.9, C(0xD9A98A, 0.62f));
            FillEllipse(c, 18.3, -26.7 + bob, 7.6, 5.8, C(0xF3D6B9));
            FillEllipse(c, 16.8, -28.2 + bob, 3.0, 1.5, C(0xFFF4E5, 0.55f));
            // 会发亮的红鼻子
            double pulse = 0.5 + 0.5 * Math.Sin(t * (b.ReactionTimer > 0 ? 9 : 2.4) + b.Id);
            FillEllipse(c, 23.8, -27.5 + bob, 7.0, 6.8, C(0xFF736D, (float)(0.09 + 0.08 * pulse)));
            FillEllipse(c, 23.8, -27.5 + bob, 4.3, 4.2, C(0xFF9187, (float)(0.11 + 0.10 * pulse)));
            FillEllipse(c, 24.2, -27.6 + bob, 3.7, 3.6, C(0xF25B63));
            FillEllipse(c, 23.1, -28.6 + bob, 1.35, 1.05, C(0xFFD2CF, 0.88f));
            // 眼睛和腮红
            FillEllipse(c, 12.4, -31.5 + bob, 2.25, 2.35, C(0x352A2A));
            FillEllipse(c, 11.75, -32.3 + bob, 0.75, 0.75, C(0xFFFFFF, 0.96f));
            FillEllipse(c, 14.5, -28.6 + bob, 2.9, 1.7, C(0xFF99A0, 0.50f));
            // 红围巾上的金铃铛
            RRect(c, -0.8, -26.0 + bob, 13.4, 4.0, 2.0, C(0xD8535E, 0.99f));
            RRect(c, 0.4, -25.6 + bob, 10.3, 1.0, 0.5, C(0xFF9696, 0.55f));
            FillEllipse(c, 6.5, -21.6 + bob, 3.15, 3.15, C(0xF9CF69));
            FillEllipse(c, 5.8, -22.2 + bob, 0.86, 0.86, C(0xFFFFFF, 0.86f));
            Line(c, 6.5, -20.9 + bob, 6.5, -19.75 + bob, 0.9, C(0xA77B42, 0.82f));
        }

        // ------------------------------------------------------------ 3 gingerbread cookie
        private void DrawGingerbread(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            uint body = 0xCC8A55, edge = 0x98613E, icing = 0xFFF9EC;
            double wave = b.ReactionTimer > 0 ? Math.Sin(t * 17 + b.Id) * 3.5 : Math.Sin(t * 2.3 + b.Id) * 0.8;
            // 糖霜描边的四肢（先在身体后面）
            double rightHandX = b.ThrowTimer > 0 ? 21.5 : 19.8;
            double rightHandY = b.ThrowTimer > 0 ? -26.5 : -17.2 - wave;
            Capsule(c, -7.5, -19.0, -19.0, -14.6 + wave * 0.8, 7.4, C(edge));
            Capsule(c, -7.5, -19.0, -19.0, -14.6 + wave * 0.8, 6.3, C(body));
            FillEllipse(c, -19.2, -14.4 + wave * 0.8, 4.0, 4.0, C(0xD99A68));
            Capsule(c, 7.5, -19.0, rightHandX, rightHandY, 7.4, C(edge));
            Capsule(c, 7.5, -19.0, rightHandX, rightHandY, 6.3, C(body));
            FillEllipse(c, rightHandX + 0.2, rightHandY + 0.1, 4.0, 4.0, C(0xD99A68));
            // 两条小姜饼腿，脚尖朝外
            Capsule(c, -5.1, -8.0, -9.3, -2.1, 7.6, C(edge)); Capsule(c, -5.1, -8.0, -9.3, -2.1, 6.5, C(body));
            Capsule(c, -9.3, -2.1, -13.2, -1.9, 6.7, C(edge)); Capsule(c, -9.3, -2.1, -13.2, -1.9, 5.7, C(body));
            Capsule(c, 5.1, -8.0, 9.3, -2.1, 7.6, C(edge)); Capsule(c, 5.1, -8.0, 9.3, -2.1, 6.5, C(body));
            Capsule(c, 9.3, -2.1, 13.2, -1.9, 6.7, C(edge)); Capsule(c, 9.3, -2.1, 13.2, -1.9, 5.7, C(body));
            // 烤得暖洋洋的方形身子
            RRect(c, -9.8, -24.2, 19.6, 21.3, 6.3, C(edge));
            RRect(c, -9.1, -23.6, 18.2, 19.9, 5.7, C(body));
            RRect(c, -7.2, -22.6, 5.5, 16.5, 2.8, C(0xE3A773, 0.55f));
            // 白色糖霜花边：手臂和腿上的小波纹
            FillEllipse(c, -14.0, -16.8 + wave * 0.55, 1.8, 1.05, C(icing, 0.90f));
            FillEllipse(c, -16.4, -15.7 + wave * 0.68, 1.5, 0.95, C(icing, 0.82f));
            FillEllipse(c, 14.2, rightHandY + (rightHandY + 17.2) * -0.25, 1.65, 1.0, C(icing, 0.88f));
            FillEllipse(c, -7.6, -3.9, 1.9, 0.95, C(icing, 0.88f));
            FillEllipse(c, 8.4, -4.0, 1.65, 0.95, C(icing, 0.82f));
            // 圆圆的饼干脑袋
            FillEllipse(c, 0, -30.2, 11.6, 10.1, C(edge));
            FillEllipse(c, 0, -30.5, 10.8, 9.3, C(0xD79A68));
            FillEllipse(c, -3.8, -34.4, 5.8, 3.0, C(0xF4C99E, 0.50f));
            // 糖霜眉毛与带笑的眼睛、嘴巴
            Line(c, -6.3, -33.8, -2.4, -34.3, 1.35, C(icing, 0.86f));
            Line(c, 2.4, -34.3, 6.3, -33.8, 1.35, C(icing, 0.86f));
            FillEllipse(c, -4.1, -31.0, 2.05, 2.25, C(0x45302B));
            FillEllipse(c, 4.1, -31.0, 2.05, 2.25, C(0x45302B));
            FillEllipse(c, -4.65, -31.7, 0.68, 0.68, C(0xFFFFFF, 0.95f));
            FillEllipse(c, 3.55, -31.7, 0.68, 0.68, C(0xFFFFFF, 0.95f));
            for (int k = -2; k <= 2; k++)
            {
                double u = k / 2.0;
                FillEllipse(c, u * 3.2, -27.0 + 1.9 * (1 - u * u), 0.83, 0.83, C(icing, 0.94f));
            }
            FillEllipse(c, -7.4, -28.3, 2.65, 1.6, C(0xF37D8D, 0.58f));
            FillEllipse(c, 7.4, -28.3, 2.65, 1.6, C(0xF37D8D, 0.58f));
            // 糖霜蝴蝶结和两颗彩色糖豆纽扣
            FillEllipse(c, -3.0, -22.1, 3.2, 2.25, C(0xEB6873));
            FillEllipse(c, 3.0, -22.1, 3.2, 2.25, C(0xEB6873));
            FillEllipse(c, -3.7, -22.5, 1.25, 0.72, C(0xFFB8BC, 0.72f));
            FillEllipse(c, 2.3, -22.5, 1.25, 0.72, C(0xFFB8BC, 0.72f));
            FillEllipse(c, 0, -22.0, 1.65, 1.65, C(0xFFE09A));
            FillEllipse(c, -0.55, -22.55, 0.55, 0.55, C(0xFFFFFF, 0.86f));
            FillEllipse(c, 0, -17.0, 2.35, 2.35, C(0xF06473));
            FillEllipse(c, -0.65, -17.7, 0.68, 0.68, C(0xFFFFFF, 0.72f));
            FillEllipse(c, 0, -11.7, 2.15, 2.15, C(0x63B68D));
            FillEllipse(c, -0.58, -12.3, 0.58, 0.58, C(0xFFFFFF, 0.74f));
            // 表面细细的烘烤小孔
            FillEllipse(c, -5.7, -9.4, 0.58, 0.58, C(0xAD6E42, 0.60f));
            FillEllipse(c, 6.0, -16.0, 0.55, 0.55, C(0xAD6E42, 0.56f));
        }

        // ------------------------------------------------------------ 4 polar bear cub
        private void DrawPolarBear(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            double bob = Math.Sin(t * 2.4 + b.Id) * 0.55;
            FillEllipse(c, -14.6, -14.8 + bob, 3.7, 3.8, C(0xF1F9FF));
            // 四只毛茸茸的熊掌
            FillEllipse(c, -8.4, -2.9, 5.3, 4.3, C(0xD1E5F4));
            FillEllipse(c, 6.3, -2.9, 5.3, 4.3, C(0xD9EBF7));
            FillEllipse(c, -8.8, -1.7, 4.3, 2.2, C(0xF3FAFF, 0.95f));
            FillEllipse(c, 5.9, -1.7, 4.3, 2.2, C(0xF7FCFF, 0.97f));
            for (int k = -1; k <= 1; k++)
            {
                FillEllipse(c, -8.8 + k * 1.65, -1.8, 0.55, 0.55, C(0xA8C9DF, 0.64f));
                FillEllipse(c, 5.9 + k * 1.65, -1.8, 0.55, 0.55, C(0xA8C9DF, 0.64f));
            }
            // 蓝白色的小胖身体
            FillEllipse(c, 0, -13.2, 15.5, 12.8, C(0xA8CADF));
            FillEllipse(c, -0.15, -13.65, 15.0, 12.3, C(0xE7F3FB));
            FillEllipse(c, 1.8, -8.8, 11.4, 6.7, C(0xC9E1F1, 0.64f));
            FillEllipse(c, -4.5, -16.7, 8.7, 6.2, C(0xFFFFFF, 0.76f));
            // 小圆耳朵
            FillEllipse(c, -7.2, -37.9 + bob, 5.7, 5.8, C(0xA9CBE0));
            FillEllipse(c, -7.1, -38.0 + bob, 5.1, 5.2, C(0xE6F3FB));
            FillEllipse(c, -7.0, -38.1 + bob, 2.95, 3.05, C(0xF6BACD, 0.82f));
            FillEllipse(c, 10.1, -38.8 + bob, 5.0, 5.2, C(0xA9CBE0));
            FillEllipse(c, 10.0, -38.9 + bob, 4.5, 4.6, C(0xEDF7FD));
            FillEllipse(c, 10.1, -39.0 + bob, 2.55, 2.65, C(0xF6BACD, 0.76f));
            // 大头和白色嘴筒
            FillEllipse(c, 3.3, -29.3 + bob, 13.4, 12.3, C(0xA5C7DD));
            FillEllipse(c, 3.2, -29.6 + bob, 12.9, 11.8, C(0xF0F8FD));
            FillEllipse(c, -0.6, -33.7 + bob, 6.1, 3.6, C(0xFFFFFF, 0.85f));
            FillEllipse(c, 9.2, -25.1 + bob, 8.5, 6.7, C(0xFFFFFF, 0.99f));
            FillEllipse(c, 13.1, -26.9 + bob, 3.35, 2.55, C(0x43515F));
            FillEllipse(c, 12.1, -27.7 + bob, 1.05, 0.67, C(0xFFFFFF, 0.57f));
            Line(c, 13.2, -24.6 + bob, 13.2, -23.0 + bob, 1.1, C(0x637383, 0.90f));
            Line(c, 13.2, -23.0 + bob, 10.6, -21.9 + bob, 1.0, C(0x637383, 0.88f));
            Line(c, 13.2, -23.0 + bob, 15.6, -22.0 + bob, 1.0, C(0x637383, 0.88f));
            // 亮晶晶的小眼睛
            FillEllipse(c, -1.3, -31.2 + bob, 2.1, 2.2, C(0x344553));
            FillEllipse(c, 8.5, -31.6 + bob, 2.1, 2.2, C(0x344553));
            FillEllipse(c, -1.95, -31.95 + bob, 0.7, 0.7, C(0xFFFFFF, 0.96f));
            FillEllipse(c, 7.85, -32.35 + bob, 0.7, 0.7, C(0xFFFFFF, 0.96f));
            FillEllipse(c, -4.1, -27.8 + bob, 3.2, 1.85, C(0xFF95AC, 0.46f));
            FillEllipse(c, 15.1, -27.1 + bob, 2.55, 1.55, C(0xFF95AC, 0.41f));
            // 红蓝条纹围巾
            double scarfSway = Math.Sin(t * 2.1 + b.Id) * 1.0;
            RRect(c, 6.7 + scarfSway, -20.8, 4.9, 11.2, 2.3, C(0x56A7C8, 0.98f));
            RRect(c, 6.9 + scarfSway, -16.2, 4.5, 1.55, 0.7, C(0xD5F2FD, 0.86f));
            RRect(c, 6.9 + scarfSway, -13.2, 4.5, 1.35, 0.65, C(0xD5F2FD, 0.80f));
            FillEllipse(c, 9.2 + scarfSway, -9.6, 3.0, 2.8, C(0x69BBD7, 0.95f));
            RRect(c, -11.3, -22.5, 23.8, 4.9, 2.4, C(0x52A5C6, 0.99f));
            RRect(c, -10.0, -22.0, 18.5, 1.4, 0.7, C(0xC8EFFD, 0.57f));
            RRect(c, -11.0, -19.8, 22.6, 1.0, 0.5, C(0x2B7E9F, 0.42f));
            if (b.ThrowTimer > 0)
            {
                FillEllipse(c, 17.6, -25.5, 5.15, 5.4, C(0xF4FAFF));
                FillEllipse(c, 18.2, -26.0, 2.55, 2.3, C(0xA6C9DF, 0.62f));
            }
        }

        // ------------------------------------------------------------ 5 cheerful little elf
        private void DrawElf(D2D1.DeviceContext c, SnowBuddy b)
        {
            double t = w.Time;
            uint green = 0x45A77F, greenDark = 0x2E8766, skin = 0xF7D6BA;
            double wave = b.ReactionTimer > 0 ? Math.Sin(t * 16 + b.Id) * 3.6 : Math.Sin(t * 2.2 + b.Id) * 1.1;
            // 绿裤子、红靴子
            Capsule(c, -4.7, -10.2, -8.3, -2.6, 6.6, C(greenDark));
            Capsule(c, 4.7, -10.2, 8.3, -2.6, 6.6, C(green));
            FillEllipse(c, -10.0, -1.9, 5.6, 2.9, C(0xD95362));
            FillEllipse(c, 10.0, -1.9, 5.6, 2.9, C(0xE25C6A));
            FillEllipse(c, -11.6, -2.6, 2.4, 1.15, C(0xFF9D9D, 0.55f));
            FillEllipse(c, 8.3, -2.6, 2.4, 1.15, C(0xFF9D9D, 0.50f));
            // 小手臂：一只总是快活地扬起来
            Capsule(c, -8.0, -20.0, -17.0, -14.7 + wave * 0.7, 6.2, C(greenDark));
            Capsule(c, -8.0, -20.0, -17.0, -14.7 + wave * 0.7, 5.1, C(green));
            FillEllipse(c, -17.2, -14.5 + wave * 0.7, 2.75, 2.75, C(skin));
            double handX = b.ThrowTimer > 0 ? 20.5 : 19.2;
            double handY = b.ThrowTimer > 0 ? -29.0 : -24.4 - wave;
            Capsule(c, 8.0, -20.0, handX, handY, 6.2, C(greenDark));
            Capsule(c, 8.0, -20.0, handX, handY, 5.1, C(green));
            FillEllipse(c, handX + 0.4, handY, 2.85, 2.85, C(skin));
            // 铃铛形绿色上衣与棕色小皮带
            FillEllipse(c, 0, -15.9, 10.7, 12.1, C(greenDark));
            FillEllipse(c, 0, -16.2, 10.1, 11.6, C(green));
            FillEllipse(c, -3.1, -19.1, 4.5, 5.7, C(0x8FDBB9, 0.50f));
            RRect(c, -10.1, -13.0, 20.2, 3.7, 1.7, C(0x85573B));
            RRect(c, -9.4, -12.45, 18.8, 0.95, 0.5, C(0xC48F63, 0.70f));
            RRect(c, -2.4, -13.4, 4.8, 4.5, 1.25, C(0xFFD36C));
            RRect(c, -1.1, -12.3, 2.2, 2.3, 0.65, C(0x85573B));
            // 尖尖的精灵耳朵，从脑袋两边探出来
            Poly(c, C(0xF1CBAE), -8.2, -32.4, -20.1, -35.0, -10.5, -27.4);
            Poly(c, C(0xF7D6BA), -9.0, -31.4, -17.2, -33.1, -10.4, -28.9);
            Poly(c, C(0xF1CBAE), 8.2, -32.4, 20.1, -35.0, 10.5, -27.4);
            Poly(c, C(0xF7D6BA), 9.0, -31.4, 17.2, -33.1, 10.4, -28.9);
            Poly(c, C(0xF2A6AE, 0.55f), -11.4, -31.5, -16.8, -33.1, -11.3, -29.5);
            Poly(c, C(0xF2A6AE, 0.55f), 11.4, -31.5, 16.8, -33.1, 11.3, -29.5);
            // 圆脸蛋、橘色小卷毛
            FillEllipse(c, 0, -30.5, 11.1, 10.1, C(0xD9A789));
            FillEllipse(c, 0, -30.7, 10.7, 9.65, C(0xF8D9BF));
            FillEllipse(c, -3.0, -35.0, 5.3, 2.6, C(0xFFEFE0, 0.52f));
            FillEllipse(c, -8.3, -33.7, 3.0, 4.6, C(0xC87143));
            FillEllipse(c, -7.4, -37.1, 4.7, 3.3, C(0xD27C4B));
            FillEllipse(c, -1.5, -38.5, 4.9, 3.0, C(0xC87143));
            FillEllipse(c, 3.4, -37.6, 4.2, 2.7, C(0xDA8754));
            FillEllipse(c, 7.7, -34.6, 3.25, 4.2, C(0xC87143));
            FillEllipse(c, -2.1, -38.3, 2.4, 1.1, C(0xEBA676, 0.62f));
            // 小眼睛、腮红、微笑
            FillEllipse(c, -3.9, -31.0, 1.95, 2.15, C(0x332D2D));
            FillEllipse(c, 4.0, -31.0, 1.95, 2.15, C(0x332D2D));
            FillEllipse(c, -4.45, -31.7, 0.68, 0.68, C(0xFFFFFF, 0.96f));
            FillEllipse(c, 3.45, -31.7, 0.68, 0.68, C(0xFFFFFF, 0.96f));
            FillEllipse(c, -6.6, -28.4, 2.65, 1.65, C(0xFF98A4, 0.54f));
            FillEllipse(c, 6.6, -28.4, 2.65, 1.65, C(0xFF98A4, 0.54f));
            Line(c, -1.7, -27.4, 0.0, -26.5, 1.05, C(0x9A5E50, 0.88f));
            Line(c, 0.0, -26.5, 1.7, -27.4, 1.05, C(0x9A5E50, 0.88f));
            FillEllipse(c, 0.0, -29.2, 1.15, 0.82, C(0xE4AE8F, 0.72f));
            // 垂向一边的红色尖帽，金色帽箍和毛球
            Poly(c, C(0xB64655), -10.8, -36.2, -9.7, -42.2, -2.7, -46.4, 5.8, -46.3, 14.2, -43.6, 22.2, -38.3, 19.0, -35.2, 11.2, -38.4, 3.5, -40.8, 10.7, -34.9);
            Poly(c, C(0xE25B6A), -10.4, -36.4, -9.2, -41.9, -2.7, -45.9, 5.6, -45.8, 13.9, -43.2, 21.4, -38.4, 18.9, -36.2, 11.1, -39.2, 2.8, -41.6, 10.2, -35.0);
            Poly(c, C(0xFF8790, 0.55f), -8.1, -40.2, -3.3, -44.5, 2.7, -45.2, 1.4, -42.6, -3.5, -40.6);
            RRect(c, -12.0, -38.2, 24.2, 3.8, 1.9, C(0xF1C563));
            RRect(c, -10.8, -37.9, 21.6, 1.1, 0.55, C(0xFFE8A9, 0.76f));
            FillEllipse(c, 22.2, -38.1, 3.4, 3.4, C(0xF8CB67));
            FillEllipse(c, 21.4, -38.8, 1.15, 1.15, C(0xFFFFFF, 0.82f));
            if (b.ReactionTimer > 0)
            {
                Sparkle(c, 10.5, -21.5, 2.1, w.Time * 0.4, C(0xFFF0B2, 0.78f));
                Sparkle(c, -15.5, -25.6, 1.6, 0.4, C(0xFFF7DC, 0.70f));
            }
        }
    }
}

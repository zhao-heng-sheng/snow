using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SnowEffect
{
    /// <summary>
    /// Native reproduction of the original settings.html window: dark gradient background,
    /// five sliders with live value labels, and 重置 / 应用 buttons. Laid out in DIP and
    /// re-scaled when the window moves to a monitor with a different DPI.
    /// </summary>
    public class SettingsForm : Form
    {
        private sealed class Slider
        {
            public string Label;
            public double Min;
            public double Max;
            public double Step;
            public double Value;
            public string Unit;
        }

        private readonly List<Slider> sliders = new List<Slider>();
        private int dragIndex = -1;
        private bool hoverReset;
        private bool hoverApply;

        public event Action<SnowSettings> Applied;

        private const float DesignWidth = 400f;
        private const float DesignHeight = 500f;
        private const float Pad = 20f;
        private const float GroupTop = 58f;
        private const float GroupHeight = 62f;
        private const float GroupGap = 10f;
        private const float ButtonTop = 430f;
        private const float ButtonHeight = 40f;

        private readonly float scale;

        private float UiScale
        {
            get { return scale; }
        }

        public SettingsForm(SnowSettings current, Icon icon)
        {
            uint systemDpi = 96;
            try
            {
                systemDpi = Native.GetDpiForSystem();
            }
            catch (Exception)
            {
                systemDpi = 96;
            }
            if (systemDpi < 48) systemDpi = 96;
            scale = systemDpi / 96f;

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            Text = "下雪特效设置";
            if (icon != null) Icon = icon;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(26, 26, 46);
            ApplyClientSize();

            Slider s1 = new Slider(); s1.Label = "雪花大小"; s1.Min = 2; s1.Max = 20; s1.Step = 1; s1.Value = current.Size; s1.Unit = "px"; sliders.Add(s1);
            Slider s2 = new Slider(); s2.Label = "雪花数量"; s2.Min = 50; s2.Max = 500; s2.Step = 1; s2.Value = current.Quantity; sliders.Add(s2);
            Slider s3 = new Slider(); s3.Label = "下落速度"; s3.Min = 1; s3.Max = 5; s3.Step = 1; s3.Value = current.Speed; sliders.Add(s3);
            Slider s4 = new Slider(); s4.Label = "积雪高度"; s4.Min = 0; s4.Max = 3000; s4.Step = 1; s4.Value = current.Accumulation; s4.Unit = "px"; sliders.Add(s4);
            Slider s5 = new Slider(); s5.Label = "积雪累计速度"; s5.Min = 0.05; s5.Max = 1; s5.Step = 0.05; s5.Value = current.AccumulationSpeed; sliders.Add(s5);
        }

        private void ApplyClientSize()
        {
            ClientSize = new Size((int)Math.Round(DesignWidth * UiScale), (int)Math.Round(DesignHeight * UiScale));
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Rectangle primary = Screen.PrimaryScreen.Bounds;
            Location = new Point(primary.Left + (primary.Width - Width) / 2,
                                 primary.Top + (primary.Height - Height) / 2);
            DebugLog.Write("settings form bounds=" + Bounds + " scale=" + scale);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            DebugLog.Write("settings shown client=" + ClientSize + " bounds=" + Bounds + " dpi=" + DeviceDpi);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            DebugLog.Write("settings resize client=" + ClientSize + " dpi=" + DeviceDpi);
        }

        private RectangleF GroupRect(int index)
        {
            float s = UiScale;
            float y = GroupTop + index * (GroupHeight + GroupGap);
            return new RectangleF(Pad * s, y * s, (DesignWidth - Pad * 2) * s, GroupHeight * s);
        }

        private RectangleF TrackRect(int index)
        {
            float s = UiScale;
            RectangleF g = GroupRect(index);
            float left = g.Left + 14f * s;
            float right = g.Right - 14f * s;
            float y = g.Top + 36f * s;
            return new RectangleF(left, y, right - left, 8f * s);
        }

        private RectangleF ResetRect()
        {
            float s = UiScale;
            return new RectangleF(Pad * s, ButtonTop * s, 170f * s, ButtonHeight * s);
        }

        private RectangleF ApplyRect()
        {
            float s = UiScale;
            return new RectangleF((DesignWidth - Pad - 170f) * s, ButtonTop * s, 170f * s, ButtonHeight * s);
        }

        private static double ValueFromX(Slider slider, RectangleF track, float x)
        {
            double t = (x - track.Left) / track.Width;
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            double v = slider.Min + t * (slider.Max - slider.Min);
            double steps = Math.Round((v - slider.Min) / slider.Step);
            v = slider.Min + steps * slider.Step;
            if (v < slider.Min) v = slider.Min;
            if (v > slider.Max) v = slider.Max;
            return v;
        }

        private static float XFromValue(Slider slider, RectangleF track)
        {
            double t = (slider.Value - slider.Min) / (slider.Max - slider.Min);
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return (float)(track.Left + t * track.Width);
        }

        private static string FormatValue(Slider slider)
        {
            string text;
            if (slider.Step >= 1)
            {
                text = ((int)Math.Round(slider.Value)).ToString();
            }
            else
            {
                text = slider.Value.ToString("0.##");
            }
            if (slider.Unit != null) text += slider.Unit;
            return text;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Fully painted in OnPaint to avoid flicker.
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            float s = UiScale;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Rectangle full = ClientRectangle;
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Point(0, 0), new Point(full.Width, full.Height),
                Color.FromArgb(0x1a, 0x1a, 0x2e), Color.FromArgb(0x0f, 0x34, 0x60)))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = new Color[] { Color.FromArgb(0x1a, 0x1a, 0x2e), Color.FromArgb(0x16, 0x21, 0x3e), Color.FromArgb(0x0f, 0x34, 0x60) };
                blend.Positions = new float[] { 0f, 0.5f, 1f };
                bg.InterpolationColors = blend;
                g.FillRectangle(bg, full);
            }

            // Fonts are specified in points, so GDI+ scales them with the monitor DPI automatically.
            using (Font titleFont = new Font("Segoe UI", 17f, FontStyle.Bold, GraphicsUnit.Point))
            using (Font labelFont = new Font("Segoe UI", 11.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (Font valueFont = new Font("Segoe UI", 12.5f, FontStyle.Bold, GraphicsUnit.Point))
            using (Font buttonFont = new Font("Segoe UI", 11.5f, FontStyle.Regular, GraphicsUnit.Point))
            using (SolidBrush white = new SolidBrush(Color.White))
            using (SolidBrush valueBrush = new SolidBrush(Color.FromArgb(0x4f, 0xc3, 0xf7)))
            using (SolidBrush trackBrush = new SolidBrush(Color.FromArgb(51, 255, 255, 255)))
            using (SolidBrush thumbBrush = new SolidBrush(Color.White))
            using (SolidBrush panelBrush = new SolidBrush(Color.FromArgb(30, 255, 255, 255)))
            using (Pen borderPen = new Pen(Color.FromArgb(51, 255, 255, 255)))
            {
                string title = "❄ 下雪特效设置 ❄";
                SizeF titleSize = g.MeasureString(title, titleFont);
                g.DrawString(title, titleFont, white, (full.Width - titleSize.Width) / 2f, 10f * s);

                for (int i = 0; i < sliders.Count; i++)
                {
                    Slider slider = sliders[i];
                    RectangleF gr = GroupRect(i);
                    float radius = 12f * s;
                    using (GraphicsPath path = RoundedRect(gr, radius))
                    {
                        g.FillPath(panelBrush, path);
                        g.DrawPath(borderPen, path);
                    }

                    g.DrawString(slider.Label, labelFont, white, gr.Left + 14f * s, gr.Top + 8f * s);

                    RectangleF tr = TrackRect(i);
                    using (GraphicsPath trackPath = RoundedRect(tr, tr.Height / 2f))
                    {
                        g.FillPath(trackBrush, trackPath);
                    }

                    float thumbX = XFromValue(slider, tr);
                    float thumbY = tr.Top + tr.Height / 2f;
                    float thumbR = 9f * s;
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                    {
                        g.FillEllipse(glow, thumbX - thumbR - 3f * s, thumbY - thumbR - 3f * s, (thumbR + 3f * s) * 2, (thumbR + 3f * s) * 2);
                    }
                    g.FillEllipse(thumbBrush, thumbX - thumbR, thumbY - thumbR, thumbR * 2, thumbR * 2);

                    string value = FormatValue(slider);
                    SizeF vs = g.MeasureString(value, valueFont);
                    g.DrawString(value, valueFont, valueBrush, gr.Right - 14f * s - vs.Width, gr.Top + 6f * s);
                }

                RectangleF reset = ResetRect();
                using (GraphicsPath rp = RoundedRect(reset, 8f * s))
                {
                    int alpha = hoverReset ? 77 : 51;
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
                    {
                        g.FillPath(b, rp);
                    }
                }
                DrawCenteredText(g, "重置", buttonFont, white, reset);

                RectangleF apply = ApplyRect();
                using (GraphicsPath ap = RoundedRect(apply, 8f * s))
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new Point((int)apply.Left, (int)apply.Top), new Point((int)apply.Right, (int)apply.Bottom),
                    Color.FromArgb(0x4f, 0xc3, 0xf7), Color.FromArgb(0x29, 0xb6, 0xf6)))
                {
                    g.FillPath(b, ap);
                }
                DrawCenteredText(g, "应用", buttonFont, white, apply);
            }
        }

        private static void DrawCenteredText(Graphics g, string text, Font font, Brush brush, RectangleF rect)
        {
            SizeF size = g.MeasureString(text, font);
            g.DrawString(text, font, brush, rect.Left + (rect.Width - size.Width) / 2f, rect.Top + (rect.Height - size.Height) / 2f);
        }

        private static GraphicsPath RoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2;
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            float s = UiScale;
            for (int i = 0; i < sliders.Count; i++)
            {
                RectangleF tr = TrackRect(i);
                RectangleF hit = new RectangleF(tr.Left - 10f * s, tr.Top - 14f * s, tr.Width + 20f * s, tr.Height + 28f * s);
                if (hit.Contains(e.X, e.Y))
                {
                    dragIndex = i;
                    sliders[i].Value = ValueFromX(sliders[i], tr, e.X);
                    Invalidate();
                    return;
                }
            }
            if (ResetRect().Contains(e.X, e.Y))
            {
                ResetSettings();
                return;
            }
            if (ApplyRect().Contains(e.X, e.Y))
            {
                ApplySettings();
                return;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool repaint = false;
            if (dragIndex >= 0)
            {
                Slider slider = sliders[dragIndex];
                slider.Value = ValueFromX(slider, TrackRect(dragIndex), e.X);
                repaint = true;
            }
            bool hReset = ResetRect().Contains(e.X, e.Y);
            bool hApply = ApplyRect().Contains(e.X, e.Y);
            if (hReset != hoverReset || hApply != hoverApply)
            {
                hoverReset = hReset;
                hoverApply = hApply;
                Cursor = (hReset || hApply) ? Cursors.Hand : Cursors.Default;
                repaint = true;
            }
            if (repaint) Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragIndex >= 0)
            {
                dragIndex = -1;
                Invalidate();
            }
        }

        private void ResetSettings()
        {
            SnowSettings d = SnowSettings.Default();
            sliders[0].Value = d.Size;
            sliders[1].Value = d.Quantity;
            sliders[2].Value = d.Speed;
            sliders[3].Value = d.Accumulation;
            sliders[4].Value = d.AccumulationSpeed;
            Invalidate();
            ApplySettings();
        }

        private void ApplySettings()
        {
            SnowSettings s = new SnowSettings();
            s.Size = (int)Math.Round(sliders[0].Value);
            s.Quantity = (int)Math.Round(sliders[1].Value);
            s.Speed = (int)Math.Round(sliders[2].Value);
            s.Accumulation = (int)Math.Round(sliders[3].Value);
            s.AccumulationSpeed = sliders[4].Value;
            Action<SnowSettings> handler = Applied;
            if (handler != null) handler(s);
        }
    }
}
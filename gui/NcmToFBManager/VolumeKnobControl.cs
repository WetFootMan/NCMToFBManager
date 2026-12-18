// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace NcmToFBManager
{
    internal sealed class VolumeKnobControl : Control
    {
        private const float StartAngle = 135.0f;
        private const float SweepAngle = 270.0f;

        private float _value = 55.0f;
        private bool _muted;
        private bool _dragging;
        private bool _hovered;
        private int _dragStartY;
        private float _dragStartValue;

        public event EventHandler ValueChanged;
        public event EventHandler MuteToggled;

        public VolumeKnobControl()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(
                ControlStyles.Selectable |
                ControlStyles.UserMouse |
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer,
                true);
            BackColor = UiTheme.BgCard;
            Size = new Size(134, 134);
            Cursor = Cursors.Hand;
        }

        public float Value
        {
            get { return _value; }
            set
            {
                float clamped = Math.Max(0.0f, Math.Min(100.0f, value));
                if (Math.Abs(clamped - _value) < 0.05f) return;
                _value = clamped;
                Invalidate();
                EventHandler h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public void SetValueSilent(float value)
        {
            float clamped = Math.Max(0.0f, Math.Min(100.0f, value));
            if (Math.Abs(clamped - _value) < 0.05f) return;
            _value = clamped;
            Invalidate();
        }

        public bool Muted
        {
            get { return _muted; }
            set
            {
                if (_muted == value) return;
                _muted = value;
                Invalidate();
            }
        }

        public static float PercentToDb(float percent)
        {
            float p = Math.Max(0.0f, Math.Min(100.0f, percent));
            if (p <= 0.01f) return -100.0f;
            return (float)(-60.0 * Math.Pow(1.0 - p / 100.0, 1.4));
        }

        public static float DbToPercent(float db)
        {
            if (db <= -60.0f) return 0.0f;
            if (db >= 0.0f) return 100.0f;
            double ratio = Math.Max(0.0, Math.Min(1.0, -db / 60.0));
            return (float)(100.0 * (1.0 - Math.Pow(ratio, 1.0 / 1.4)));
        }

        public static float DbToLinear(float db)
        {
            if (db <= -99.0f) return 0.0f;
            if (db >= 0.0f) return 1.0f;
            return (float)Math.Pow(10.0, db / 20.0);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                _dragStartY = e.Y;
                _dragStartValue = _value;
                Capture = true;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging) return;
            float delta = (_dragStartY - e.Y) * 0.65f;
            Value = _dragStartValue + delta;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Invalidate();
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left)
            {
                EventHandler h = MuteToggled;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float step = e.Delta > 0 ? 2.5f : -2.5f;
            Value = _value + step;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Right)
            {
                Value = _value + 2.0f;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Left)
            {
                Value = _value - 2.0f;
                e.Handled = true;
            }
            else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.M)
            {
                EventHandler h = MuteToggled;
                if (h != null) h(this, EventArgs.Empty);
                e.Handled = true;
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush bg = new SolidBrush(BackColor))
            {
                e.Graphics.FillRectangle(bg, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int side = Math.Min(Width, Height) - 24;
            if (side < 32) return;
            float cx = Width / 2.0f;
            float cy = Height / 2.0f;
            float r = side / 2.0f;
            RectangleF arcRect = new RectangleF(cx - r, cy - r, side, side);

            // Outer radial scale ticks
            for (int i = 0; i <= 10; i++)
            {
                float frac = i / 10.0f;
                double tickRad = (StartAngle + SweepAngle * frac) * Math.PI / 180.0;
                float t1 = r + 5.0f;
                float t2 = r + ((i % 5 == 0) ? 9.5f : 7.5f);
                bool activeTick = !_muted && (_value / 100.0f) >= frac - 0.01f;
                Color tickColor = activeTick ? Color.FromArgb(110, 185, 255) : Color.FromArgb(66, 77, 98);
                using (Pen tp = new Pen(tickColor, (i % 5 == 0) ? 1.6f : 1.1f))
                {
                    tp.StartCap = LineCap.Round;
                    tp.EndCap = LineCap.Round;
                    g.DrawLine(tp,
                        cx + (float)(Math.Cos(tickRad) * t1),
                        cy + (float)(Math.Sin(tickRad) * t1),
                        cx + (float)(Math.Cos(tickRad) * t2),
                        cy + (float)(Math.Sin(tickRad) * t2));
                }
            }

            // Recessed track arc
            using (Pen trackPen = new Pen(Color.FromArgb(38, 46, 62), 7.0f))
            {
                trackPen.StartCap = LineCap.Round;
                trackPen.EndCap = LineCap.Round;
                g.DrawArc(trackPen, arcRect, StartAngle, SweepAngle);
            }

            // Active glowing arc
            float activeSweep = SweepAngle * (_value / 100.0f);
            Color accent = _muted ? UiTheme.AccentRed : UiTheme.AccentCyan;
            Color accentEnd = _muted ? UiTheme.AccentRed : UiTheme.AccentBlue;
            if (activeSweep > 0.5f)
            {
                if (!_muted)
                {
                    using (Pen glowPen = new Pen(Color.FromArgb(48, 56, 189, 248), 11.0f))
                    {
                        glowPen.StartCap = LineCap.Round;
                        glowPen.EndCap = LineCap.Round;
                        g.DrawArc(glowPen, arcRect, StartAngle, activeSweep);
                    }
                }
                using (LinearGradientBrush arcGrad = new LinearGradientBrush(
                    new RectangleF(arcRect.X - 6, arcRect.Y - 6, arcRect.Width + 12, arcRect.Height + 12),
                    accentEnd, accent, 45.0f))
                using (Pen activePen = new Pen(arcGrad, 7.0f))
                {
                    activePen.StartCap = LineCap.Round;
                    activePen.EndCap = LineCap.Round;
                    g.DrawArc(activePen, arcRect, StartAngle, activeSweep);
                }
            }

            // Drop shadow + metallic machined dial
            float knobR = r - 10.0f;
            RectangleF shadowRect = new RectangleF(cx - knobR, cy - knobR + 2.5f, knobR * 2.0f, knobR * 2.0f);
            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(110, 8, 10, 14)))
            {
                g.FillEllipse(shadowBrush, shadowRect);
            }

            RectangleF knobRect = new RectangleF(cx - knobR, cy - knobR, knobR * 2.0f, knobR * 2.0f);
            using (LinearGradientBrush bodyBrush = new LinearGradientBrush(
                knobRect, Color.FromArgb(46, 54, 72), Color.FromArgb(24, 29, 40), 90.0f))
            {
                g.FillEllipse(bodyBrush, knobRect);
            }
            Color rimColor = _dragging || Focused ? UiTheme.AccentBlue : (_hovered ? UiTheme.BorderHover : Color.FromArgb(64, 76, 98));
            using (Pen borderPen = new Pen(rimColor, 1.5f))
            {
                g.DrawEllipse(borderPen, knobRect);
            }

            // Indicator dot/line near rim
            double rad = (StartAngle + activeSweep) * Math.PI / 180.0;
            float ix1 = cx + (float)(Math.Cos(rad) * (knobR * 0.56f));
            float iy1 = cy + (float)(Math.Sin(rad) * (knobR * 0.56f));
            float ix2 = cx + (float)(Math.Cos(rad) * (knobR * 0.84f));
            float iy2 = cy + (float)(Math.Sin(rad) * (knobR * 0.84f));
            using (Pen indPen = new Pen(accent, 3.2f))
            {
                indPen.StartCap = LineCap.Round;
                indPen.EndCap = LineCap.Round;
                g.DrawLine(indPen, ix1, iy1, ix2, iy2);
            }

            // Center percentage + dB text
            string centerText = _muted ? "MUTE" : ((int)Math.Round(_value)).ToString(CultureInfo.InvariantCulture) + "%";
            float db = _muted ? -100.0f : PercentToDb(_value);
            string subText = _muted ? "已静音" : (db <= -99.0f ? "-∞ dB" : db.ToString("F1", CultureInfo.InvariantCulture) + " dB");

            using (Font fMain = new Font(Font.FontFamily, 11.5f, FontStyle.Bold))
            using (Font fSub = new Font(Font.FontFamily, 7.75f, FontStyle.Regular))
            using (SolidBrush bMain = new SolidBrush(_muted ? Color.FromArgb(248, 113, 113) : UiTheme.TextPrimary))
            using (SolidBrush bSub = new SolidBrush(_muted ? Color.FromArgb(248, 113, 113) : UiTheme.TextSecondary))
            {
                SizeF szMain = g.MeasureString(centerText, fMain);
                SizeF szSub = g.MeasureString(subText, fSub);
                float totalH = szMain.Height + szSub.Height - 3.0f;
                float topY = cy - totalH / 2.0f;
                g.DrawString(centerText, fMain, bMain, cx - szMain.Width / 2.0f, topY);
                g.DrawString(subText, fSub, bSub, cx - szSub.Width / 2.0f, topY + szMain.Height - 3.0f);
            }
        }
    }

    internal sealed class AudioLevelBar : Control
    {
        private float _levelDbfs = -100.0f;
        private float _peakHoldDbfs = -100.0f;

        public AudioLevelBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = UiTheme.BgCard;
            Size = new Size(460, 34);
        }

        public void SetLevels(float currentDbfs, float peakDbfs)
        {
            float c = Math.Max(-60.0f, Math.Min(0.0f, currentDbfs));
            float p = Math.Max(-60.0f, Math.Min(0.0f, peakDbfs));
            if (Math.Abs(c - _levelDbfs) < 0.2f && Math.Abs(p - _peakHoldDbfs) < 0.2f) return;
            _levelDbfs = c;
            _peakHoldDbfs = p;
            Invalidate();
        }

        private static float DbfsToFraction(float dbfs)
        {
            if (dbfs <= -60.0f) return 0.0f;
            if (dbfs >= 0.0f) return 1.0f;
            return (dbfs + 60.0f) / 60.0f;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush outer = new SolidBrush(BackColor))
            {
                e.Graphics.FillRectangle(outer, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int barHeight = Math.Max(14, Height - 16);
            RectangleF trough = new RectangleF(0.5f, 0.5f, Width - 1.5f, barHeight);
            using (GraphicsPath path = UiTheme.RoundedRect(trough, 5.0f))
            using (SolidBrush bg = new SolidBrush(UiTheme.BgInput))
            using (Pen border = new Pen(UiTheme.BorderSubtle, 1.0f))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            const int segments = 40;
            float padX = 4.0f;
            float padY = 3.5f;
            float innerW = Math.Max(10.0f, trough.Width - padX * 2.0f);
            float segStep = innerW / segments;
            float segW = Math.Max(2.0f, segStep - 2.0f);
            float segH = Math.Max(4.0f, barHeight - padY * 2.0f);

            float levelFrac = DbfsToFraction(_levelDbfs);
            float peakFrac = DbfsToFraction(_peakHoldDbfs);
            int litCount = (int)Math.Floor(levelFrac * segments + 0.001f);
            int peakSeg = peakFrac > 0.01f ? Math.Min(segments - 1, Math.Max(0, (int)Math.Floor(peakFrac * segments))) : -1;

            for (int i = 0; i < segments; i++)
            {
                float frac = (i + 1) / (float)segments;
                Color baseCol;
                if (frac < 0.70f) baseCol = Color.FromArgb(34, 197, 94);
                else if (frac < 0.90f) baseCol = Color.FromArgb(245, 158, 11);
                else baseCol = Color.FromArgb(239, 68, 68);

                Color drawCol;
                if (i == peakSeg)
                {
                    drawCol = Color.FromArgb(248, 250, 252);
                }
                else if (i < litCount)
                {
                    drawCol = baseCol;
                }
                else
                {
                    drawCol = Color.FromArgb(30, 36, 48);
                }

                RectangleF segRect = new RectangleF(trough.X + padX + i * segStep, trough.Y + padY, segW, segH);
                using (GraphicsPath segPath = UiTheme.RoundedRect(segRect, 1.5f))
                using (SolidBrush sb = new SolidBrush(drawCol))
                {
                    g.FillPath(sb, segPath);
                }
            }

            // Scale labels under the LED meter
            int[] ticks = new int[] { -60, -48, -36, -24, -12, -6, 0 };
            using (Font f = new Font(Font.FontFamily, 7.25f, FontStyle.Regular))
            using (SolidBrush tb = new SolidBrush(UiTheme.TextMuted))
            {
                foreach (int db in ticks)
                {
                    float frac = DbfsToFraction(db);
                    string label = db == 0 ? "0 dBFS" : db.ToString(CultureInfo.InvariantCulture);
                    SizeF sz = g.MeasureString(label, f);
                    float x = trough.X + padX + innerW * frac - sz.Width / 2.0f;
                    x = Math.Max(0.0f, Math.Min(Width - sz.Width, x));
                    g.DrawString(label, f, tb, x, barHeight + 2.0f);
                }
            }
        }
    }
}

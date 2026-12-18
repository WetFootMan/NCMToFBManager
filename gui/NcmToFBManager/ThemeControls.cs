// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NcmToFBManager
{
    internal enum ButtonKind
    {
        Primary,
        Success,
        Warning,
        Danger,
        Secondary,
        Ghost
    }

    internal static class UiTheme
    {
        public static readonly Color BgCanvas = Color.FromArgb(18, 21, 28);
        public static readonly Color BgSidebar = Color.FromArgb(23, 27, 36);
        public static readonly Color BgCard = Color.FromArgb(27, 32, 43);
        public static readonly Color BgSubCard = Color.FromArgb(20, 24, 33);
        public static readonly Color BgInput = Color.FromArgb(17, 21, 30);
        public static readonly Color BorderSubtle = Color.FromArgb(44, 52, 68);
        public static readonly Color BorderHover = Color.FromArgb(68, 82, 108);

        public static readonly Color TextPrimary = Color.FromArgb(238, 242, 247);
        public static readonly Color TextSecondary = Color.FromArgb(156, 167, 186);
        public static readonly Color TextMuted = Color.FromArgb(108, 119, 138);

        public static readonly Color AccentBlue = Color.FromArgb(59, 130, 246);
        public static readonly Color AccentBlueHover = Color.FromArgb(79, 146, 255);
        public static readonly Color AccentCyan = Color.FromArgb(56, 189, 248);
        public static readonly Color AccentGreen = Color.FromArgb(34, 197, 94);
        public static readonly Color AccentGreenHover = Color.FromArgb(52, 211, 110);
        public static readonly Color AccentAmber = Color.FromArgb(245, 158, 11);
        public static readonly Color AccentAmberHover = Color.FromArgb(251, 176, 45);
        public static readonly Color AccentRed = Color.FromArgb(239, 68, 68);
        public static readonly Color AccentRedHover = Color.FromArgb(248, 92, 92);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void EnableDarkTitleBar(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int enabled = 1;
                if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
                }
            }
            catch { }
        }

        public static GraphicsPath RoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2.0f;
            if (d <= 0.5f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            if (d > bounds.Width) d = bounds.Width;
            if (d > bounds.Height) d = bounds.Height;
            RectangleF arc = new RectangleF(bounds.Location, new SizeF(d, d));
            path.AddArc(arc, 180, 90);
            arc.X = bounds.Right - d;
            path.AddArc(arc, 270, 90);
            arc.Y = bounds.Bottom - d;
            path.AddArc(arc, 0, 90);
            arc.X = bounds.Left;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class RoundedCard : Panel
    {
        private int _cornerRadius = 12;
        private Color _cardBackColor = UiTheme.BgCard;
        private Color _borderColor = UiTheme.BorderSubtle;
        private string _title = "";

        public RoundedCard()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = UiTheme.BgCanvas;
        }

        public int CornerRadius
        {
            get { return _cornerRadius; }
            set { _cornerRadius = Math.Max(0, value); Invalidate(); }
        }

        public Color CardBackColor
        {
            get { return _cardBackColor; }
            set { _cardBackColor = value; Invalidate(); }
        }

        public Color BorderColor
        {
            get { return _borderColor; }
            set { _borderColor = value; Invalidate(); }
        }

        public string Title
        {
            get { return _title; }
            set { _title = value ?? ""; Invalidate(); }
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

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (rect.Width <= 2 || rect.Height <= 2) return;

            using (GraphicsPath path = UiTheme.RoundedRect(rect, _cornerRadius))
            using (SolidBrush fill = new SolidBrush(_cardBackColor))
            using (Pen border = new Pen(_borderColor, 1.0f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            if (!string.IsNullOrEmpty(_title))
            {
                using (Font f = new Font(Font.FontFamily, 9.5f, FontStyle.Bold))
                using (SolidBrush tb = new SolidBrush(UiTheme.TextSecondary))
                {
                    g.DrawString(_title, f, tb, 16.0f, 12.0f);
                }
            }
        }
    }

    internal sealed class ModernButton : Control
    {
        private ButtonKind _kind = ButtonKind.Secondary;
        private int _cornerRadius = 8;
        private bool _hovered;
        private bool _pressed;

        public ModernButton()
        {
            SetStyle(
                ControlStyles.Selectable |
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = UiTheme.BgCard;
            ForeColor = UiTheme.TextPrimary;
            Cursor = Cursors.Hand;
            Size = new Size(120, 36);
        }

        public ButtonKind Kind
        {
            get { return _kind; }
            set { _kind = value; Invalidate(); }
        }

        public int CornerRadius
        {
            get { return _cornerRadius; }
            set { _cornerRadius = Math.Max(2, value); Invalidate(); }
        }

        public void PerformClick()
        {
            if (Enabled) OnClick(EventArgs.Empty);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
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
            _pressed = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                _pressed = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
            }
        }

        private void ResolveColors(out Color fill, out Color border, out Color text)
        {
            fill = Color.FromArgb(38, 45, 60);
            border = UiTheme.BorderSubtle;
            text = UiTheme.TextPrimary;

            if (_kind == ButtonKind.Primary)
            {
                fill = _pressed ? Color.FromArgb(44, 108, 215) : (_hovered ? UiTheme.AccentBlueHover : UiTheme.AccentBlue);
                border = Color.FromArgb(90, 155, 255);
                text = Color.White;
            }
            else if (_kind == ButtonKind.Success)
            {
                fill = _pressed ? Color.FromArgb(24, 158, 74) : (_hovered ? UiTheme.AccentGreenHover : UiTheme.AccentGreen);
                border = Color.FromArgb(72, 219, 128);
                text = Color.FromArgb(10, 26, 16);
            }
            else if (_kind == ButtonKind.Warning)
            {
                fill = _pressed ? Color.FromArgb(52, 42, 22) : (_hovered ? Color.FromArgb(62, 48, 24) : Color.FromArgb(45, 36, 20));
                border = UiTheme.AccentAmber;
                text = Color.FromArgb(252, 211, 77);
            }
            else if (_kind == ButtonKind.Danger)
            {
                fill = _pressed ? Color.FromArgb(185, 42, 42) : (_hovered ? UiTheme.AccentRedHover : Color.FromArgb(68, 28, 32));
                border = UiTheme.AccentRed;
                text = Color.FromArgb(254, 215, 215);
            }
            else if (_kind == ButtonKind.Ghost)
            {
                fill = _pressed ? Color.FromArgb(34, 41, 56) : (_hovered ? Color.FromArgb(30, 36, 49) : UiTheme.BgSubCard);
                border = _hovered ? UiTheme.BorderHover : UiTheme.BorderSubtle;
                text = UiTheme.TextSecondary;
            }
            else
            {
                fill = _pressed ? Color.FromArgb(44, 52, 68) : (_hovered ? Color.FromArgb(50, 59, 78) : Color.FromArgb(38, 45, 60));
                border = _hovered ? UiTheme.BorderHover : UiTheme.BorderSubtle;
                text = UiTheme.TextPrimary;
            }

            if (!Enabled)
            {
                fill = Color.FromArgb(28, 32, 42);
                border = UiTheme.BorderSubtle;
                text = UiTheme.TextMuted;
            }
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

            Color fillColor;
            Color borderColor;
            Color textColor;
            ResolveColors(out fillColor, out borderColor, out textColor);

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = UiTheme.RoundedRect(rect, _cornerRadius))
            using (SolidBrush fill = new SolidBrush(fillColor))
            using (Pen border = new Pen(borderColor, 1.0f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            using (StringFormat sf = new StringFormat())
            using (SolidBrush tb = new SolidBrush(textColor))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                RectangleF textRect = new RectangleF(6.0f, 1.0f, Math.Max(1.0f, Width - 12.0f), Math.Max(1.0f, Height - 2.0f));
                g.DrawString(Text ?? "", Font, tb, textRect, sf);
            }
        }
    }

    internal sealed class SidebarNavButton : Control
    {
        private bool _selected;
        private bool _hovered;
        private string _glyph = "•";

        public SidebarNavButton()
        {
            SetStyle(
                ControlStyles.Selectable |
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = UiTheme.BgSidebar;
            ForeColor = UiTheme.TextSecondary;
            Cursor = Cursors.Hand;
            Size = new Size(160, 40);
        }

        public bool Selected
        {
            get { return _selected; }
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        public string Glyph
        {
            get { return _glyph; }
            set { _glyph = value ?? ""; Invalidate(); }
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

            if (_selected || _hovered)
            {
                Color bg = _selected ? Color.FromArgb(36, 44, 62) : Color.FromArgb(30, 36, 49);
                RectangleF rect = new RectangleF(1.0f, 1.0f, Width - 2.0f, Height - 2.0f);
                using (GraphicsPath path = UiTheme.RoundedRect(rect, 8.0f))
                using (SolidBrush fill = new SolidBrush(bg))
                {
                    g.FillPath(fill, path);
                }
            }

            if (_selected)
            {
                RectangleF bar = new RectangleF(2.0f, 9.0f, 3.5f, Height - 18.0f);
                using (GraphicsPath barPath = UiTheme.RoundedRect(bar, 1.5f))
                using (SolidBrush accent = new SolidBrush(UiTheme.AccentBlue))
                {
                    g.FillPath(accent, barPath);
                }
            }

            Color fg = _selected ? UiTheme.TextPrimary : (_hovered ? Color.FromArgb(208, 216, 228) : UiTheme.TextSecondary);
            using (Font gf = new Font(Font.FontFamily, 10.0f, _selected ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush gb = new SolidBrush(_selected ? UiTheme.AccentCyan : fg))
            using (Font tf = new Font(Font.FontFamily, 9.5f, _selected ? FontStyle.Bold : FontStyle.Regular))
            using (SolidBrush tb = new SolidBrush(fg))
            {
                g.DrawString(_glyph, gf, gb, 14.0f, (Height - gf.Height) / 2.0f);
                g.DrawString(Text ?? "", tf, tb, 38.0f, (Height - tf.Height) / 2.0f);
            }
        }
    }

    internal sealed class StatusBadge : Control
    {
        private Color _dotColor = UiTheme.TextMuted;
        private Color _pillBg = Color.FromArgb(33, 39, 52);
        private Color _pillBorder = UiTheme.BorderSubtle;

        public StatusBadge()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = UiTheme.BgSubCard;
            ForeColor = UiTheme.TextPrimary;
            Size = new Size(110, 24);
        }

        public void SetBadge(string text, Color dotColor, Color pillBg, Color pillBorder, Color textColor)
        {
            Text = text ?? "";
            _dotColor = dotColor;
            _pillBg = pillBg;
            _pillBorder = pillBorder;
            ForeColor = textColor;
            Invalidate();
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

            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (GraphicsPath path = UiTheme.RoundedRect(rect, Height / 2.0f))
            using (SolidBrush fill = new SolidBrush(_pillBg))
            using (Pen border = new Pen(_pillBorder, 1.0f))
            {
                g.FillPath(fill, path);
                g.DrawPath(border, path);
            }

            float dotSize = 7.0f;
            float dotY = (Height - dotSize) / 2.0f;
            using (SolidBrush dot = new SolidBrush(_dotColor))
            {
                g.FillEllipse(dot, 10.0f, dotY, dotSize, dotSize);
            }

            using (Font f = new Font(Font.FontFamily, 8.25f, FontStyle.Bold))
            using (SolidBrush tb = new SolidBrush(ForeColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Near;
                sf.LineAlignment = StringAlignment.Center;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                RectangleF textRect = new RectangleF(21.0f, 0.0f, Math.Max(1.0f, Width - 26.0f), Height);
                g.DrawString(Text ?? "", f, tb, textRect, sf);
            }
        }
    }
}

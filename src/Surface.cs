using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ScreenCollector
{
    internal static class Palette
    {
        internal static readonly Color Blue = Color.FromArgb(37, 99, 235);
        internal static readonly Color Teal = Color.FromArgb(13, 148, 136);
        internal static readonly Color Ink = Color.FromArgb(24, 39, 65);
        internal static readonly Color Muted = Color.FromArgb(84, 101, 126);
        internal static readonly Color Line = Color.FromArgb(221, 228, 238);
        internal static readonly Color Paper = Color.FromArgb(244, 247, 252);
        internal static readonly Color Red = Color.FromArgb(195, 56, 59);

        internal static GraphicsPath Rounded(Rectangle rect, int radius)
        {
            int d = Math.Min(Math.Max(2, 2 * radius), Math.Min(rect.Width, rect.Height));
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Panel(Graphics g, Rectangle rect, int radius, Color fill, Color stroke)
        {
            using (var path = Rounded(rect, radius))
            using (var b = new SolidBrush(fill))
            using (var p = new Pen(stroke))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }
        }
    }

    internal sealed class ActionButton : Button
    {
        public Color Accent = Palette.Ink;
        public bool Solid;
        private bool hover, pressed;
        public ActionButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = Solid ? Accent : Color.White;
            Color ink = Solid ? Color.White : Accent;
            Color edge = Solid ? fill : Palette.Line;
            if (!Enabled)
            {
                fill = Solid ? Color.FromArgb(202, 213, 228) : Palette.Paper;
                ink = Solid ? Color.White : Color.FromArgb(138, 151, 170);
                edge = fill;
            }
            else if (hover || pressed)
            {
                fill = Solid ? ControlPaint.Dark(fill, pressed ? .2f : .04f) : Palette.Paper;
                edge = Solid ? fill : Accent;
            }
            g.Clear(BackColor);
            Palette.Panel(g, new Rectangle(1, 1, Width - 3, Height - 3), Height / 4, fill, edge);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -6, -6), ink, fill);
        }
    }

    // One compact control with a visible current value and keyboard navigation.
    internal sealed class SensitivityBar : Control
    {
        private int value = 55;
        internal int Value { get { return value; } }
        internal SensitivityBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            AccessibleName = "变化检测灵敏度";
            AccessibleRole = AccessibleRole.Slider;
            AccessibleDescription = "左右方向键调整，Home 最低，End 最高";
            TabStop = true;
        }
        private void Set(int n)
        {
            value = Math.Min(100, Math.Max(1, n));
            Invalidate();
        }
        protected override bool IsInputKey(Keys k)
        {
            return k == Keys.Left || k == Keys.Right || k == Keys.Home || k == Keys.End || base.IsInputKey(k);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Set(value - 1);
            if (e.KeyCode == Keys.Right) Set(value + 1);
            if (e.KeyCode == Keys.Home) Set(1);
            if (e.KeyCode == Keys.End) Set(100);
            base.OnKeyDown(e);
        }
        private int TrackWidth { get { return Math.Max(1, Width - 2 * Height); } }
        private void Seek(int x) { Set(1 + (int)Math.Round(99.0 * (x - Height / 3) / TrackWidth)); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { Focus(); Capture = true; Seek(e.X); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Capture && e.Button == MouseButtons.Left) Seek(e.X);
            base.OnMouseMove(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int x = Height / 3, y = Height / 2, size = Height / 4;
            int thumb = x + (value - 1) * TrackWidth / 99;
            Color color = Enabled ? Palette.Blue : Palette.Muted;
            using (var muted = new Pen(Palette.Line, Math.Max(3, Height / 7)))
            using (var blue = new Pen(color, muted.Width))
            using (var b = new SolidBrush(color))
            {
                muted.StartCap = muted.EndCap = LineCap.Round;
                g.DrawLine(muted, x, y, x + TrackWidth, y);
                g.DrawLine(blue, x, y, thumb, y);
                g.FillEllipse(b, thumb - size, y - size, size * 2, size * 2);
                g.FillEllipse(Brushes.White, thumb - size/2, y - size/2, size, size);
            }
            TextRenderer.DrawText(g, value.ToString(), Font, ClientRectangle, color,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}

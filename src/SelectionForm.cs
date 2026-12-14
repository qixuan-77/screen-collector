using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenCollector
{
    [Flags]
    internal enum DragPart
    {
        None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8, Move = 16, Draw = 32
    }

    // All coordinates are physical pixels in the virtual desktop, including negative origins.
    internal static class SelectionGeometry
    {
        internal const int Minimum = 8;
        internal static int Clamp(int value, int low, int high)
        {
            return Math.Max(low, Math.Min(high, value));
        }

        internal static DragPart Hit(Rectangle box, Point p, int grip)
        {
            if (box.Width <= 0 || box.Height <= 0 ||
                !Rectangle.Inflate(box, grip, grip).Contains(p)) return DragPart.Draw;
            // A tiny rectangle still needs a usable centre to drag.
            int xGrip = Math.Min(grip, (box.Width - 4) / 2);
            int yGrip = Math.Min(grip, (box.Height - 4) / 2);
            DragPart hit = DragPart.None;
            if (p.X <= box.Left + xGrip) hit |= DragPart.Left;
            else if (p.X >= box.Right - xGrip) hit |= DragPart.Right;
            if (p.Y <= box.Top + yGrip) hit |= DragPart.Top;
            else if (p.Y >= box.Bottom - yGrip) hit |= DragPart.Bottom;
            return hit == DragPart.None ? DragPart.Move : hit;
        }

        internal static Rectangle Drag(Rectangle box, Rectangle limits, DragPart part,
            Point start, Point current)
        {
            int dx = current.X - start.X, dy = current.Y - start.Y;
            if (part == DragPart.Move)
                return new Rectangle(Clamp(box.X + dx, limits.Left, limits.Right - box.Width),
                    Clamp(box.Y + dy, limits.Top, limits.Bottom - box.Height), box.Width, box.Height);

            if (part == DragPart.Draw)
            {
                int x = Clamp(current.X, limits.Left, limits.Right);
                int y = Clamp(current.Y, limits.Top, limits.Bottom);
                return Rectangle.FromLTRB(Math.Min(start.X, x), Math.Min(start.Y, y),
                    Math.Max(start.X, x), Math.Max(start.Y, y));
            }

            int l = box.Left, t = box.Top, r = box.Right, b = box.Bottom;
            if ((part & DragPart.Left) != 0) l = Clamp(l + dx, limits.Left, r - Minimum);
            if ((part & DragPart.Top) != 0) t = Clamp(t + dy, limits.Top, b - Minimum);
            if ((part & DragPart.Right) != 0) r = Clamp(r + dx, l + Minimum, limits.Right);
            if ((part & DragPart.Bottom) != 0) b = Clamp(b + dy, t + Minimum, limits.Bottom);
            return Rectangle.FromLTRB(l, t, r, b);
        }
    }

    internal sealed class SelectionForm : Form
    {
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(
            IntPtr monitor, int kind, out uint x, out uint y);

        private static readonly Color Blue = Color.FromArgb(37, 99, 235);
        private static readonly Color Teal = Color.FromArgb(13, 148, 136);
        private readonly Rectangle desktop, limits, oldMonitor;
        private readonly bool inner;
        private readonly Bitmap still;
        private Rectangle box, original;
        private Point start;
        private DragPart dragging;
        private string warning = "";
        private enum Action { None, Cancel, Accept }
        private Action pressed;
        private readonly Screen[] displays;

        internal Rectangle Selected { get { return box; } }
        private Color Accent { get { return inner ? Teal : Blue; } }

        internal SelectionForm(Rectangle capture, Rectangle monitor, bool selectingMonitor)
        {
            desktop = SystemInformation.VirtualScreen;
            displays = Screen.AllScreens;
            inner = selectingMonitor;
            if (inner && !Desktop.OnScreens(capture))
                throw new ArgumentException("请先选择有效的采集区域。");
            limits = inner ? capture : desktop;
            oldMonitor = monitor;
            box = inner ? monitor : capture;
            if (!limits.Contains(box) || !Desktop.OnScreens(box)) box = Rectangle.Empty;

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            Bounds = desktop;
            Text = inner ? "选择监测区域" : "选择采集区域";
            Cursor = Cursors.Cross;
            // Capture once, before any overlay pixels can appear. Never persisted.
            still = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
            try { Desktop.Read(desktop, still); }
            catch { still.Dispose(); throw; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && still != null) still.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnShown(EventArgs e)
        {
            Bounds = desktop;
            Activate();
            base.OnShown(e);
        }

        protected override void WndProc(ref Message m)
        {
            // One borderless window spans all screens. Scale the controls per screen
            // instead of accepting WM_DPICHANGED's suggested single-screen bounds.
            if (m.Msg == 0x02E0) { m.Result = IntPtr.Zero; return; }
            if (m.Msg == 0x007E && Visible) DialogResult = DialogResult.Cancel;
            base.WndProc(ref m);
        }

        private static float ScaleAt(Point point)
        {
            uint x, y;
            return GetDpiForMonitor(MonitorFromPoint(point, 2), 0, out x, out y) == 0
                ? x / 96f : 1f;
        }

        private Point Physical(Point client)
        {
            return new Point(client.X + desktop.X, client.Y + desktop.Y);
        }

        private Point Boundary(Point p)
        {
            // The pointer cannot reach the exclusive right/bottom edge of a display.
            foreach (Screen screen in displays)
            {
                Rectangle bounds = screen.Bounds;
                if (!bounds.Contains(p)) continue;
                if (p.X == bounds.Right - 1 && bounds.Right <= limits.Right) p.X++;
                if (p.Y == bounds.Bottom - 1 && bounds.Bottom <= limits.Bottom) p.Y++;
                break;
            }
            return p;
        }

        private void Confirm()
        {
            if (dragging != DragPart.None) return;
            if (box.Width < SelectionGeometry.Minimum || box.Height < SelectionGeometry.Minimum)
                warning = "请框选至少 8 × 8 像素";
            else if (!Desktop.OnScreens(box))
                warning = "请避开显示器之间的空白区域";
            else
            {
                DialogResult = DialogResult.OK;
                return;
            }
            Invalidate();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            else if (e.KeyCode == Keys.Enter) Confirm();
            else if (dragging == DragPart.None && !box.IsEmpty)
            {
                int dx = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0;
                int dy = e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Down ? 1 : 0;
                if (dx == 0 && dy == 0) return;
                box = SelectionGeometry.Drag(box, limits, DragPart.Move, Point.Empty, new Point(dx, dy));
                warning = "";
                Invalidate();
            }
            else return;
            e.Handled = e.SuppressKeyPress = true;
        }

        private DragPart Hit(Point p)
        {
            if ((ModifierKeys & Keys.Control) != 0) return DragPart.Draw;
            return SelectionGeometry.Hit(box, p, (int)Math.Round(6 * ScaleAt(p)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right) { DialogResult = DialogResult.Cancel; return; }
            if (e.Button != MouseButtons.Left) return;
            Point p = Physical(e.Location);
            pressed = ButtonAt(p);
            if (pressed != Action.None) return;
            DragPart part = Hit(p);
            if (part == DragPart.Draw && !limits.Contains(p))
            {
                warning = "请在蓝色采集区域内拖动";
                Invalidate();
                return;
            }
            if (e.Clicks > 1 && box.Contains(p) && part != DragPart.Draw) { Confirm(); return; }
            warning = "";
            original = box;
            dragging = part;
            start = Boundary(p);
            if (part == DragPart.Draw) box = Rectangle.Empty;
            Capture = true;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = Physical(e.Location);
            if (dragging != DragPart.None)
            {
                Rectangle changed = SelectionGeometry.Drag(original, limits, dragging, start, Boundary(p));
                if (box != changed) { box = changed; Invalidate(); }
                return;
            }
            if (ButtonAt(p) != Action.None) { Cursor = Cursors.Hand; return; }
            switch (Hit(p))
            {
                case DragPart.Move: Cursor = Cursors.SizeAll; break;
                case DragPart.Left: case DragPart.Right: Cursor = Cursors.SizeWE; break;
                case DragPart.Top: case DragPart.Bottom: Cursor = Cursors.SizeNS; break;
                case DragPart.Left | DragPart.Top: case DragPart.Right | DragPart.Bottom:
                    Cursor = Cursors.SizeNWSE; break;
                case DragPart.Left | DragPart.Bottom: case DragPart.Right | DragPart.Top:
                    Cursor = Cursors.SizeNESW; break;
                default: Cursor = limits.Contains(p) ? Cursors.Cross : Cursors.No; break;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            Point p = Physical(e.Location);
            if (pressed != Action.None)
            {
                Action action = pressed;
                pressed = Action.None;
                if (action != ButtonAt(p)) return;
                if (action == Action.Accept) Confirm();
                else DialogResult = DialogResult.Cancel;
                return;
            }
            if (dragging == DragPart.None) return;
            box = SelectionGeometry.Drag(original, limits, dragging, start, Boundary(p));
            dragging = DragPart.None;
            Capture = false;
            if (box.Width < SelectionGeometry.Minimum || box.Height < SelectionGeometry.Minimum)
            {
                box = original;
                warning = "选区太小，已还原。最小 8 × 8";
            }
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && dragging != DragPart.None)
            {
                box = original;
                dragging = DragPart.None;
                Invalidate();
            }
        }

        private struct Bar
        {
            internal Rectangle Body, Cancel, Accept;
            internal float Scale;
        }

        private Bar Toolbar(Rectangle screen)
        {
            var bar = new Bar();
            float s = Math.Min(ScaleAt(screen.Location), screen.Width / 590f);
            int w = (int)(564 * s), h = (int)(56 * s), gap = (int)(18 * s);
            bar.Scale = s;
            bar.Body = new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top + gap, w, h);
            Rectangle focus = box.IsEmpty && inner ? limits : box;
            if (focus.IntersectsWith(bar.Body) && focus.Top < screen.Top + screen.Height / 2)
                bar.Body.Y = screen.Bottom - gap - h;
            bar.Accept = new Rectangle(bar.Body.Right - (int)(100 * s), bar.Body.Y + (int)(10 * s),
                (int)(90 * s), (int)(36 * s));
            bar.Cancel = bar.Accept;
            bar.Cancel.Offset(-(int)(95 * s), 0);
            return bar;
        }

        private Action ButtonAt(Point p)
        {
            if ((ModifierKeys & Keys.Control) != 0) return Action.None;
            foreach (Screen display in displays)
            {
                if (!display.Bounds.Contains(p)) continue;
                Bar bar = Toolbar(display.Bounds);
                if (bar.Accept.Contains(p)) return Action.Accept;
                if (bar.Cancel.Contains(p)) return Action.Cancel;
            }
            return Action.None;
        }

        private static void Panel(Graphics g, Rectangle r, Color color, int radius)
        {
            using (var path = new GraphicsPath())
            using (var fill = new SolidBrush(color))
            {
                int d = radius * 2;
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(fill, path);
            }
        }

        private static void Label(Graphics g, string text, Rectangle area, Color color, float size, bool bold)
        {
            using (var font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular,
                GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(color))
            using (var format = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(text, font, ink, area, format);
        }

        private void PaintBar(Graphics g, Bar bar)
        {
            float s = bar.Scale;
            var body = bar.Body;
            Panel(g, body, Color.FromArgb(249, 17, 27, 46), (int)(12 * s));
            Panel(g, bar.Cancel, Color.FromArgb(47, 60, 80), (int)(7 * s));
            Panel(g, bar.Accept, Accent, (int)(7 * s));
            var title = new Rectangle(body.Left + (int)(6 * s), body.Y, (int)(120 * s), body.Height);
            var help = Rectangle.FromLTRB(title.Right, body.Top, bar.Cancel.Left, body.Bottom);
            Label(g, Text, title, Color.White, 16 * s, true);
            string hint = box.IsEmpty ? (inner ? "在蓝框内拖动，选中变化内容" : "按住鼠标左键拖动框选")
                : "拖动调整   ·   Ctrl + 拖动重画";
            Label(g, warning.Length == 0 ? hint : warning, help,
                warning.Length == 0 ? Color.FromArgb(201, 214, 234) : Color.FromArgb(255, 205, 116), 14 * s, false);
            Label(g, "取消  Esc", bar.Cancel, Color.White, 14 * s, false);
            Label(g, "确认  Enter", bar.Accept, Color.White, 14 * s, true);
        }

        private void Outline(Graphics g, Rectangle r, bool monitor, bool editable)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            Color accent = monitor ? Teal : Blue;
            float s = ScaleAt(r.Location);
            int border = Math.Max(2, (int)(2 * s));
            g.SmoothingMode = SmoothingMode.None;
            Rectangle edge = Rectangle.FromLTRB(r.Left - 1, r.Top - 1, r.Right, r.Bottom);
            using (var contrast = new Pen(Color.FromArgb(220, Color.White), border + 2))
            using (var pen = new Pen(accent, border))
            {
                g.DrawRectangle(contrast, edge);
                g.DrawRectangle(pen, edge);
                if (editable && dragging == DragPart.None)
                {
                    int d = Math.Max(3, Math.Min((int)(5 * s), Math.Min(r.Width, r.Height) / 4));
                    foreach (int x in new[] {r.Left, r.Left + r.Width / 2, r.Right})
                    foreach (int y in new[] {r.Top, r.Top + r.Height / 2, r.Bottom})
                    {
                        if (x != r.Left && x != r.Right && y != r.Top && y != r.Bottom) continue;
                        var grip = new Rectangle(x - d, y - d, 2 * d, 2 * d);
                        g.FillRectangle(Brushes.White, grip);
                        g.DrawRectangle(pen, grip);
                    }
                }
            }
        }

        private static Rectangle Caption(Graphics g, Rectangle r, bool monitor, Rectangle other)
        {
            if (r.Width <= 0 || r.Height <= 0) return Rectangle.Empty;
            Rectangle screen = Screen.FromPoint(r.Location).Bounds;
            float s = ScaleAt(r.Location);
            int w = (int)(192 * s), h = (int)(30 * s), pad = (int)(11 * s);
            int x = SelectionGeometry.Clamp(r.X, screen.Left, screen.Right - w);
            int y = r.Y - h - pad;
            var tag = new Rectangle(x, y, w, h);
            if (tag.Top < screen.Top || tag.IntersectsWith(other))
            {
                tag.Y = r.Bottom + pad;
                if (tag.Bottom > screen.Bottom || tag.IntersectsWith(other))
                {
                    tag.Y = Math.Min(r.Top + pad, screen.Bottom - h);
                    if (tag.IntersectsWith(other)) tag.Y = other.Bottom + 1;
                }
            }
            Panel(g, tag, monitor ? Teal : Blue, (int)(6 * s));
            Label(g, (monitor ? "监测  " : "采集  ") + r.Width + " × " + r.Height + " px",
                tag, Color.White, 14 * s, true);
            return tag;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.DrawImageUnscaled(still, 0, 0);
            g.TranslateTransform(-desktop.Left, -desktop.Top);
            Rectangle outer = inner ? limits : box;
            Rectangle watch = inner ? box : (box.Contains(oldMonitor) ? oldMonitor : Rectangle.Empty);
            GraphicsState state = g.Save();
            if (outer.Width > 0 && outer.Height > 0) g.ExcludeClip(outer);
            using (var dim = new SolidBrush(Color.FromArgb(132, 8, 15, 28))) g.FillRectangle(dim, desktop);
            g.Restore(state);
            if (inner)
            {
                state = g.Save();
                if (watch.Width > 0 && watch.Height > 0) g.ExcludeClip(watch);
                using (var shade = new SolidBrush(Color.FromArgb(44, 7, 21, 40))) g.FillRectangle(shade, outer);
                g.Restore(state);
            }
            Outline(g, outer, false, !inner);
            Outline(g, watch, true, inner);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle caption = Caption(g, outer, false, Rectangle.Empty);
            Caption(g, watch, true, caption);
            if (dragging == DragPart.None)
                foreach (Screen screen in displays) PaintBar(g, Toolbar(screen.Bounds));
        }
    }
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ScreenCollector
{
    internal sealed partial class MainForm : Form
    {
        private readonly ActionButton chooseCapture = new ActionButton { Text = "选择外框", Accent = Palette.Blue };
        private readonly ActionButton chooseMonitor = new ActionButton { Text = "选择内框", Accent = Color.FromArgb(8, 119, 109) };
        private readonly ActionButton browse = new ActionButton { Text = "浏览…" };
        private readonly ActionButton open = new ActionButton { Text = "打开目录" };
        private readonly ActionButton toggle = new ActionButton { Text = "开始采集", Accent = Palette.Blue, Solid = true };
        private readonly NumericUpDown seconds = new NumericUpDown {
            DecimalPlaces = 1, Increment = .1M, Minimum = .1M, Maximum = 60M,
            Value = .5M, TextAlign = HorizontalAlignment.Center, AccessibleName = "稳定等待时间（秒）"
        };
        private readonly TextBox folder = new TextBox { BorderStyle = BorderStyle.None, AccessibleName = "图片保存目录" };
        private readonly SensitivityBar sensitivity = new SensitivityBar();
        private readonly ToolTip tips = new ToolTip { ShowAlways = true };
        private Font small, normal, bold, headline, countFont;
        private float scale = 1f;
        private string heading = "已停止", hint = "先选择外框，再框住要监测的细节。";
        private Color statusColor = Palette.Muted;
        private long count;
        private int percent;

        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);

        private void InitView()
        {
            Text = Title;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            BackColor = Palette.Paper;
            StartPosition = FormStartPosition.Manual;
            Controls.AddRange(new Control[] { chooseCapture, chooseMonitor, seconds, sensitivity, folder, browse, open, toggle });
            int order = 0;
            foreach (Control c in Controls) { c.TabIndex = order++; c.BackColor = Color.White; }
            toggle.BackColor = Palette.Paper;
            tips.SetToolTip(seconds, "连续稳定满此时间才会保存。可调范围为 0.1 到 60 秒。");
            tips.SetToolTip(sensitivity, "默认 55。小字变化漏截可向右调，压缩噪声引起重复截图可向左调。");
            tips.SetToolTip(toggle, "开始时若主窗口挡住选区，会自动最小化。采集中可按 Ctrl + Alt + F8 停止。");
            var primary = Screen.PrimaryScreen.WorkingArea;
            Location = primary.Location;
            ScaleView(GetDpiForWindow(Handle));
            Location = new Point(primary.X + Math.Max(0, (primary.Width - Width) / 2),
                                 primary.Y + Math.Max(0, (primary.Height - Height) / 2));
        }

        private int Px(int value) { return (int)Math.Round(value * scale); }
        private Rectangle Box(int x, int y, int width, int height)
        {
            return new Rectangle(Px(x), Px(y), Px(width), Px(height));
        }
        private Font Face(float size, bool heavy)
        {
            return new Font("Microsoft YaHei UI", size * scale,
                heavy ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        private void ReleaseFonts()
        {
            foreach (var f in new[] { small, normal, bold, headline, countFont }) if (f != null) f.Dispose();
        }
        private void ScaleView(uint dpi)
        {
            SuspendLayout();
            var work = Screen.FromHandle(Handle).WorkingArea;
            scale = Math.Min(Math.Max(1f, dpi / 96f),
                Math.Max(.75f, Math.Min((work.Height - 50 * dpi / 96f) / 534f, (work.Width - 20f) / 584f)));
            var oldFonts = new[] { small, normal, bold, headline, countFont };
            small = Face(12, false);
            normal = Face(14, false);
            bold = Face(14, true);
            headline = Face(20, true);
            countFont = Face(25, true);
            ClientSize = new Size(Px(584), Px(534));
            foreach (Control control in Controls) control.Font = normal;
            chooseCapture.Font = chooseMonitor.Font = sensitivity.Font = toggle.Font = bold;
            chooseCapture.Bounds = Box(440, 99, 102, 36);
            chooseMonitor.Bounds = Box(440, 163, 102, 36);
            seconds.Bounds = Box(41, 274, 94, 31);
            sensitivity.Bounds = Box(240, 270, 302, 31);
            browse.Bounds = Box(382, 383, 70, 35);
            open.Bounds = Box(458, 383, 84, 35);
            folder.Bounds = Box(50, 400, 311, 22);
            folder.Top = Px(400) - folder.Height / 2;
            toggle.Bounds = Box(399, 457, 165, 51);
            ResumeLayout();
            foreach (Font font in oldFonts) if (font != null) font.Dispose();
            Invalidate();
        }
        private void Write(Graphics g, string text, Font f, Color color, int x, int y, int w, int h, bool right = false)
        {
            TextRenderer.DrawText(g, text, f, Box(x, y, w, h), color,
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter |
                (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }
        private void DrawRegion(Graphics g, bool outer, int top)
        {
            Rectangle r = outer ? capture : monitor;
            Color color = outer ? Palette.Blue : Palette.Teal;
            var pale = outer ? Color.FromArgb(235, 242, 255) : Color.FromArgb(228, 248, 244);
            Palette.Panel(g, Box(41, top + 13, 38, 38), Px(10), pale, pale);
            using (var pen = new Pen(color, 1.7f * scale))
            {
                if (!outer) pen.DashStyle = DashStyle.Dot;
                g.DrawRectangle(pen, Box(49, top + 24, 21, 16));
                if (!outer) using (var b = new SolidBrush(color)) g.FillRectangle(b, Box(54, top + 29, 11, 6));
            }
            Write(g, outer ? "采集区域" : "监测区域", bold, Palette.Ink, 94, top + 10, 82, 22);
            Write(g, outer ? "外框" : "内框", small, color, 166, top + 10, 60, 22);
            string description = outer ? "框选需要完整保存的画面" : "只框选文字、数字或图标等变化部分";
            if (!r.IsEmpty)
                description = String.Format("{0} × {1} 像素     左上角 ({2}, {3})", r.Width, r.Height, r.X, r.Y);
            Write(g, description, small, Palette.Muted, 94, top + 33, 335, 21);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (normal == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Icon != null) g.DrawIcon(Icon, Box(20, 19, 46, 46));
            Write(g, Title, headline, Palette.Ink, 78, 15, 315, 29);
            Write(g, "内框内容稳定后，自动保存外框画面", small, Palette.Muted, 79, 45, 315, 21);
            Write(g, "本次已保存", small, Palette.Muted, 420, 15, 140, 18, true);
            Write(g, count.ToString(), countFont, Palette.Blue, 372, 30, 165, 36, true);
            Write(g, "张", normal, Palette.Muted, 544, 36, 21, 26);
            Palette.Panel(g, Box(20, 85, 544, 128), Px(14), Color.White, Palette.Line);
            Palette.Panel(g, Box(20, 227, 544, 208), Px(14), Color.White, Palette.Line);
            using (var p = new Pen(Palette.Line))
            {
                g.DrawLine(p, Px(41), Px(149), Px(542), Px(149));
                g.DrawLine(p, Px(41), Px(338), Px(542), Px(338));
                g.DrawLine(p, Px(217), Px(247), Px(217), Px(319));
            }
            DrawRegion(g, true, 85);
            DrawRegion(g, false, 149);
            Write(g, "稳定等待时间", bold, Palette.Ink, 41, 243, 165, 23);
            Write(g, "秒", normal, Palette.Muted, 146, 273, 47, 25);
            Write(g, "持续稳定后才保存", small, Palette.Muted, 41, 303, 171, 21);
            Write(g, "变化检测灵敏度", bold, Palette.Ink, 240, 243, 190, 23);
            Write(g, "过滤噪声", small, Palette.Muted, 240, 303, 110, 21);
            Write(g, "识别细微变化", small, Palette.Muted, 393, 303, 149, 21, true);
            Write(g, "图片保存目录", bold, Palette.Ink, 41, 351, 185, 23);
            Write(g, "PNG  ·  原始像素", small, Palette.Muted, 302, 352, 240, 22, true);
            Palette.Panel(g, Box(41, 383, 330, 34), Px(7), Color.White, Palette.Line);
            using (var dot = new SolidBrush(statusColor))
            {
                g.FillEllipse(dot, Box(25, 467, 9, 9));
                if (percent > 0)
                {
                    using (var line = new SolidBrush(Palette.Line)) g.FillRectangle(line, Box(25, 514, 350, 3));
                    g.FillRectangle(dot, Box(25, 514, 350 * percent / 100, 3));
                }
            }
            Write(g, heading, bold, statusColor, 44, 459, 342, 25);
            Write(g, hint, small, Palette.Muted, 25, 486, 366, 23);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) tips.Dispose();
            base.Dispose(disposing);
            if (disposing) ReleaseFonts();
        }
    }
}

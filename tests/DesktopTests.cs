using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// No app test hooks. Send window messages only to the process launched here.
// Only the app's own UI and the opaque DEMO surface should be saved.
internal sealed class DemoSurface : Form
{
    internal static readonly Rectangle Inner = new Rectangle(309, 100, 164, 86);
    private Bitmap displayed;

    internal DemoSurface(Screen screen)
    {
        var area = screen.WorkingArea;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        Text = "DEMO  ·  自动采集验证";
        Bounds = new Rectangle(area.X + area.Width / 2 - 272, area.Y + area.Height / 2 - 160, 544, 320);
        BackColor = Color.FromArgb(237, 241, 248);
        ShowInTaskbar = false;
        Display(12, 0);
    }

    internal Rectangle Outer { get { return RectangleToScreen(new Rectangle(16, 16, 512, 288)); } }
    internal Rectangle MonitorBox { get { var r = Inner; r.Offset(Outer.Location); return r; } }

    internal static Bitmap Render(int value, int phase)
    {
        var b = new Bitmap(512, 288, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(b))
        using (var back = new LinearGradientBrush(new Point(0, 0), new Point(512, 288),
            Color.FromArgb(13, 33, 66), Color.FromArgb(34, 67, 120)))
        using (var header = new Font("Segoe UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var digit = new Font("Consolas", 16f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(Color.FromArgb(12, 34, 57)))
        using (var accent = new SolidBrush(Color.FromArgb(79, 227, 194)))
        {
            g.FillRectangle(back, 0, 0, 512, 288);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.DrawString("DEMO    /    LOCAL CAPTURE", header, Brushes.White, 29, 24);
            g.DrawString("MOTION", header, accent, 29, 226);
            g.DrawString("MONITOR", header, accent, 309, 226);
            for (int i = 0; i < 25; ++i)
            {
                int h = 14 + (int)(59 * (1 + Math.Sin((i + phase) * Math.PI / 12)));
                g.FillRectangle(i < 12 ? accent : Brushes.DodgerBlue, 33 + 9 * i, 145 - h/2, 5, h);
            }
            g.FillEllipse(accent, 27 + phase * 9, 261, 7, 7);
            g.FillRectangle(Brushes.White, Inner);
            g.DrawString(value.ToString(), digit, ink, 381, 132);
            // Phase code outside the monitored region enables an independent full-frame comparison.
            g.FillRectangle(Brushes.Black, 489, 265, 8, 8);
            using (var code = new SolidBrush(Color.FromArgb(phase + 32, 170, 255)))
                g.FillRectangle(code, 489, 265, 8, 8);
            g.DrawRectangle(Pens.LightSteelBlue, 0, 0, 511, 287);
        }
        return b;
    }
    internal void Display(int value, int phase)
    {
        Display(Render(value, phase));
    }
    internal void Display(Bitmap frame)
    {
        var old = displayed;
        displayed = frame;
        Refresh();
        if (old != null) old.Dispose();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (displayed != null) e.Graphics.DrawImageUnscaled(displayed, 16, 16);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && displayed != null) displayed.Dispose();
        base.Dispose(disposing);
    }
}

internal static class DesktopTests
{
    private delegate bool Visitor(IntPtr h, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Visitor callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr w, Visitor callback, IntPtr param);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w, out int id);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr w);
    [DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr w, int id);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr w);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr w, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr w, ref Point p);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr w, int command);
    [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr w, IntPtr dc, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr w, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr w, int m, IntPtr param, StringBuilder text);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr SendMessage(IntPtr w, int m, IntPtr param, string text);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr w, int m, IntPtr param, IntPtr data);
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int L,T,R,B; }

    private static Process app;
    private static IntPtr main, button, pathEdit, timeEdit;
    private static DemoSurface demo;
    private static string directory, root;
    private static readonly Stopwatch clock = Stopwatch.StartNew();
    private static string Text(IntPtr w)
    {
        var sb = new StringBuilder(1024);
        SendMessage(w, 0xD, (IntPtr)1024, sb);
        return sb.ToString();
    }
    private static string Class(IntPtr w)
    {
        var sb = new StringBuilder(200);
        GetClassName(w, sb, 200);
        return sb.ToString();
    }
    private static void Post(IntPtr w, int message, int param, int data)
    {
        int pid;
        GetWindowThreadProcessId(w, out pid);
        if (app.HasExited || pid != app.Id || !PostMessage(w, message, (IntPtr)param, (IntPtr)data))
            throw new Exception("Target window unavailable.");
    }
    private static IntPtr Find(string title, bool child)
    {
        IntPtr result = IntPtr.Zero;
        Visitor visit = delegate(IntPtr w, IntPtr unused)
        {
            int pid;
            GetWindowThreadProcessId(w, out pid);
            if (pid == app.Id && IsWindowVisible(w) && Text(w) == title)
            {
                result = w;
                return false;
            }
            return true;
        };
        if (child) EnumChildWindows(main, visit, IntPtr.Zero);
        else EnumWindows(visit, IntPtr.Zero);
        return result;
    }
    private static void Wait(int ms)
    {
        long end = clock.ElapsedMilliseconds + ms;
        do { Application.DoEvents(); Thread.Sleep(8); } while (clock.ElapsedMilliseconds < end);
    }
    private static void Until(Func<bool> predicate, string label, int ms = 5000)
    {
        long start = clock.ElapsedMilliseconds;
        while (!predicate())
        {
            if (app.HasExited || clock.ElapsedMilliseconds - start > ms)
                throw new Exception("Timeout: " + label + " / " + (app.HasExited ? "exited " + app.ExitCode : Text(main)));
            Wait(16);
        }
    }
    private static void Assert(bool valid, string label)
    {
        if (!valid) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    private static void Preview(string name)
    {
        NativeRect size;
        GetClientRect(main, out size);
        using (var bmp = new Bitmap(size.R, size.B, PixelFormat.Format32bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr dc = g.GetHdc();
            bool ok;
            try { ok = PrintWindow(main, dc, 3); }
            finally { g.ReleaseHdc(dc); }
            if (ok) bmp.Save(Path.Combine(root, name + ".png"), ImageFormat.Png);
        }
    }
    private static void Region(bool inner)
    {
        string link = inner ? "选择内框" : "选择外框";
        string title = inner ? "选择监测区域" : "选择采集区域";
        IntPtr w = Find(link, true);
        Assert(w != IntPtr.Zero && IsWindowEnabled(w), "enabled " + link);
        Post(w, 0xf5, 0, 0); // BM_CLICK
        IntPtr pick = IntPtr.Zero;
        Until(() => (pick = Find(title, false)) != IntPtr.Zero, title);
        Wait(245);
        Point p = Point.Empty;
        ClientToScreen(pick, ref p);
        var r = inner ? demo.MonitorBox : demo.Outer;
        Console.WriteLine("select " + r + ", window origin " + p);
        r.Offset(-p.X, -p.Y);
        Post(pick, 0x201, 1, (r.Top << 16) | (r.Left & 65535));
        Post(pick, 0x200, 1, (r.Bottom << 16) | (r.Right & 65535));
        Post(pick, 0x202, 0, (r.Bottom << 16) | (r.Right & 65535));
        Wait(150);
        Post(pick, 0x100, 13, 0);
        Until(() => IsWindowVisible(main) && Find(inner ? "调整内框" : "调整外框", true) != IntPtr.Zero, "confirm " + title);
        Wait(170);
    }
    private static void OpenApp(string path, bool preview)
    {
        app = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = root });
        Until(() => (main = Find("屏幕图片采集器", false)) != IntPtr.Zero, "main window");
        Wait(400);
        Console.WriteLine("PID " + app.Id + " DPI app=" + GetDpiForWindow(main) + ", fixture=" + GetDpiForWindow(demo.Handle));
        if (preview) Preview("主界面");
        button = Find("开始采集", true);
        pathEdit = timeEdit = IntPtr.Zero;
        EnumChildWindows(main, delegate(IntPtr w, IntPtr unused)
        {
            string t = Text(w);
            if (Class(w).ToUpperInvariant().Contains("EDIT"))
            {
                if (t.EndsWith("截图")) pathEdit = w;
                if (t == "0.5" || t == "0,5") timeEdit = w;
            }
            return true;
        }, IntPtr.Zero);
        Assert(button != IntPtr.Zero && pathEdit != IntPtr.Zero && timeEdit != IntPtr.Zero, "UI start, directory, 0.5s");
        Region(false);
        Region(true);
        if (preview) Preview("已框选");
        demo.TopMost = true;
        demo.BringToFront();
        Wait(280);
    }
    private static void SetDirectory(string dir)
    {
        directory = Path.Combine(root, dir);
        Directory.CreateDirectory(directory);
        SendMessage(pathEdit, 12, IntPtr.Zero, directory);
        Assert(Text(pathEdit) == directory, "target " + dir);
    }
    private static int Files() { return Directory.GetFiles(directory, "*.png").Length; }
    private static void Start()
    {
        Post(button, 0xf5, 0, 0);
        Until(() => Text(button) == "停止采集", "start");
        if (!IsIconic(main)) ShowWindowAsync(main, 6);
        Until(() => IsIconic(main), "minimize");
    }
    private static void Stop()
    {
        Post(button, 0xf5, 0, 0);
        Until(() => Text(button) == "开始采集" && !IsIconic(main), "stop");
        Wait(120);
    }
    private static void CloseApp()
    {
        if (app == null || app.HasExited) return;
        if (main != IntPtr.Zero) Post(main, 16, 0, 0);
        Until(() => app.HasExited, "clean exit");
        app.Dispose();
        app = null;
        main = IntPtr.Zero;
    }
    private static void Play(int value, int duration, bool animate, int motion, int before, int expected, int minimum)
    {
        long start = clock.ElapsedMilliseconds;
        int i = 0, eventAt = -1;
        demo.Display(value, 0);
        while (clock.ElapsedMilliseconds - start < duration)
        {
            int elapsed = (int)(clock.ElapsedMilliseconds - start);
            int tick = elapsed / 42;
            if (tick != i && (animate || motion != 0))
            {
                i = tick;
                demo.Display(motion == 0 ? value : value + tick % motion, animate ? tick % 24 : 0);
            }
            if (eventAt < 0 && Files() > before) eventAt = elapsed;
            Application.DoEvents();
            Thread.Sleep(8);
        }
        Console.WriteLine("DEMO value=" + value + " outerMotion=" + animate + " innerMotion=" + motion +
            " duration=" + (clock.ElapsedMilliseconds - start) + "ms event=" + eventAt + "ms files=" + Files() + " " + Text(main));
        Assert(Files() == expected && (expected == before || eventAt >= minimum), "file count and timing");
    }
    private static string Png(int index) { return Path.Combine(directory, index.ToString("D6") + ".png"); }
    private static string Hash(string path)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "");
    }
    private static void CheckPixels(params int[] values)
    {
        for (int i = 0; i < values.Length; ++i)
        using (var b = new Bitmap(Png(i + 1)))
        {
            Assert(b.RawFormat.Guid == ImageFormat.Png.Guid && b.Width == 512 && b.Height == 288, "PNG 512x288 #" + (i+1));
            int phase = b.GetPixel(491, 267).R - 32;
            Assert(phase >= 0 && phase < 24, "phase code " + phase);
            int diff = 0;
            using (var expected = DemoSurface.Render(values[i], phase))
                for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                    if (b.GetPixel(x,y).ToArgb() != expected.GetPixel(x,y).ToArgb()) diff++;
            Assert(diff == 0, "full frame #" + (i+1) + " digit=" + values[i] + " different pixels=" + diff);
        }
    }
    private static string PixelHash(Bitmap frame)
    {
        var data = frame.LockBits(new Rectangle(0,0,frame.Width,frame.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var rgb = new byte[frame.Width * frame.Height * 4];
            for (int y=0; y<frame.Height; ++y)
                Marshal.Copy(IntPtr.Add(data.Scan0, data.Stride*y),rgb,frame.Width*y*4,frame.Width*4);
            for (int a=3; a<rgb.Length; a+=4) rgb[a]=255;
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(rgb));
        }
        finally { frame.UnlockBits(data); }
    }
    private static void Video()
    {
        SetDirectory("压缩视频");
        using (var video = new DemoVideo(Path.Combine(root,"DEMO.avi")))
        {
            Console.WriteLine("DEMO AVI " + video.Decoder + " " + DemoVideo.Fps + "fps, frames=" + DemoVideo.FrameCount);
            demo.Display(video.Read(0));
            Wait(120);
            Start();
            long start = clock.ElapsedMilliseconds;
            int count = 0;
            var hashes = new string[DemoVideo.FrameCount];
            for (int i = 0; i < DemoVideo.FrameCount; ++i)
            {
                var decoded = video.Read(i);
                hashes[i] = PixelHash(decoded);
                demo.Display(decoded);
                while (clock.ElapsedMilliseconds - start < (i+1) * 1000 / DemoVideo.Fps)
                {
                    Application.DoEvents();
                    Thread.Sleep(3);
                }
                if (Files() != count)
                {
                    count = Files();
                    Console.WriteLine("Video event " + count + " at " + (clock.ElapsedMilliseconds - start) + "ms / frame " + i);
                }
            }
            Assert(IsIconic(main), "minimized during actual AVI playback");
            Stop();
            Assert(Files()==3,"3 PNGs from 12 / short 99 / 13 / 12 video");
            int[] lo = { 0,54,78 }, hi = {48,78,114};
            for (int i=0; i<3; ++i)
            using (var actual = new Bitmap(Png(i+1)))
            {
                string hash = PixelHash(actual);
                int index = Array.IndexOf(hashes, hash, lo[i], hi[i]-lo[i]);
                Assert(index>=0 && actual.Size == demo.Outer.Size && actual.RawFormat.Guid == ImageFormat.Png.Guid,
                    "exact RGB match to a decoded frame of segment " + (i+1) + ", frame=" + index);
            }
        }
    }
    private static void FailureCase()
    {
        // A regular file deliberately supplied as a directory, with no ACL changes.
        string existing = Path.Combine(root, "DEMO.avi");
        string hash = Hash(existing);
        SendMessage(pathEdit, 12, IntPtr.Zero, existing);
        Post(button, 0xf5, 0, 0);
        IntPtr warning = IntPtr.Zero;
        Until(delegate
        {
            EnumWindows(delegate(IntPtr w,IntPtr param)
            {
                int pid;
                GetWindowThreadProcessId(w, out pid);
                if (pid == app.Id && IsWindowVisible(w) && Class(w)=="#32770") warning = w;
                return true;
            },IntPtr.Zero);
            return warning != IntPtr.Zero;
        },"invalid directory dialog");
        bool expected = false;
        EnumChildWindows(warning,delegate(IntPtr w,IntPtr param)
        {
            if (Text(w).Contains("无法使用保存目录")) expected = true;
            return true;
        }, IntPtr.Zero);
        IntPtr ok = GetDlgItem(warning, 1);
        Console.WriteLine("DEMO error prompt=" + expected + ", OK control=" + (ok != IntPtr.Zero));
        if (ok != IntPtr.Zero) Post(ok, 0xf5, 0, 0);
        else Post(warning, 0x10, 0, 0);
        Until(() => !IsWindowVisible(warning) && IsWindowEnabled(main), "warning dismissed");
        Assert(expected && hash == Hash(existing), "explicit directory error, original file unchanged");
        Wait(180);
        Preview("目录异常");
    }
    private static void Occlusion()
    {
        SetDirectory("遮挡");
        demo.Display(31,0);
        Start();
        Play(31, 1200, false, 0, 0, 1, 500);
        ShowWindowAsync(main, 9);
        Until(() => Text(main).Contains("遮挡"), "paused on overlapping restore");
        Play(32, 1050, false, 0, 1, 1, 0);
        ShowWindowAsync(main, 6);
        Until(() => IsIconic(main), "re-minimize");
        Play(32, 1250, true, 0, 1, 2, 500);
        CloseApp();
        demo.Display(33,0);
        Wait(860);
        Assert(Files() == 2,"exit during capture, no subsequent files");
        CheckPixels(31,32);
    }
    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        root = AppDomain.CurrentDomain.BaseDirectory;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            foreach (var s in Screen.AllScreens) Console.WriteLine(s.DeviceName + " " + s.Bounds);
            Console.WriteLine("DEMO desktop / EXE SHA256 " + Hash(args[0]));
            using (demo = new DemoSurface(Screen.AllScreens[int.Parse(args[1])]))
            {
                demo.Show();
                Wait(200);
                OpenApp(args[0], true);
                Assert(demo.Outer.Size == new Size(512,288), "physical size");
                Video();
                FailureCase();
                if (Boolean.Parse(args[2]))
                {
                    CloseApp();
                    Console.WriteLine("PASS desktop video DEMO");
                    return 0;
                }
                SetDirectory("基础");
                Start();
                Play(12, 11000, true, 0, 0, 1, 500);
                Assert(IsIconic(main), "minimized and running");
                Play(12, 450, false, 0, 1, 1, 0);
                Play(13, 1100, false, 0, 1, 2, 500);
                Play(99, 240, false, 0, 2, 2, 0);
                Play(14, 1050, true, 0, 2, 3, 500);
                Play(88, 235, true, 0, 3, 3, 0);
                Play(14, 1000, true, 0, 3, 3, 0);
                Play(30, 1650, true, 25, 3, 3, 0);
                Play(16, 1100, false, 0, 3, 4, 500);
                Stop();
                Play(19, 1000, true, 0, 4, 4, 0);
                CheckPixels(12, 13, 14, 16);
                SetDirectory("往返");
                demo.Display(12,0);
                Start();
                Play(12, 1000, true, 0, 0, 1, 500);
                Play(13, 1000, true, 0, 1, 2, 500);
                Play(12, 1000, true, 0, 2, 3, 500);
                Stop();
                CheckPixels(12, 13, 12);
                string before = Hash(Png(1)) + Hash(Png(2)) + Hash(Png(3));
                demo.TopMost = false;
                CloseApp();
                demo.Display(24,0);
                OpenApp(args[0], false);
                SetDirectory("往返");
                for (int k = 0; k < 7; ++k) Post(timeEdit, 0x100, 38, 0);
                Wait(180);
                Assert(Text(timeEdit).Replace(',', '.') == "1.2", "changed time to " + Text(timeEdit));
                Start();
                Play(24, 2050, false, 0, 3, 4, 1200);
                Play(25, 1700, false, 0, 4, 5, 1200);
                Stop();
                Assert(before == Hash(Png(1)) + Hash(Png(2)) + Hash(Png(3)), "restart preserves all existing files");
                CheckPixels(12, 13, 12, 24, 25);
                demo.TopMost = false;
                Wait(320);
                Preview("已停止");
                CloseApp();
                if (Screen.FromControl(demo).Primary)
                {
                    OpenApp(args[0], false);
                    Occlusion();
                }
            }
            Console.WriteLine("PASS packaged desktop DEMO");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("FAILED " + ex);
            try { CloseApp(); } catch (Exception e) { Console.WriteLine(e.Message); }
            return 1;
        }
    }
}

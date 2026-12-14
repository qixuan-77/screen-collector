using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ScreenCollector
{
    internal static class Desktop
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WindowRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h,
            IntPtr src, int sx, int sy, uint flags);

        public static bool Covers(IntPtr hwnd, Rectangle area)
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            WindowRect r;
            if (!GetWindowRect(hwnd, out r)) return true;
            var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            bounds.Inflate(18, 18); // Give window shadows some space.
            return bounds.IntersectsWith(area);
        }

        public static bool OnScreens(Rectangle area)
        {
            if (area.Width < 8 || area.Height < 8) return false;
            using (var remaining = new Region(area))
            using (var identity = new System.Drawing.Drawing2D.Matrix())
            {
                foreach (Screen s in Screen.AllScreens) remaining.Exclude(s.Bounds);
                return remaining.GetRegionScans(identity).Length == 0;
            }
        }

        // Coordinates passed to GDI are physical pixels (see app.manifest).
        public static void Read(Rectangle area, Bitmap destination)
        {
            IntPtr source = GetDC(IntPtr.Zero);
            if (source == IntPtr.Zero) throw new InvalidOperationException("当前桌面不可读取。");
            try
            {
                using (Graphics graphics = Graphics.FromImage(destination))
                {
                    IntPtr dst = graphics.GetHdc();
                    try
                    {
                        if (!BitBlt(dst, 0, 0, area.Width, area.Height, source,
                            area.Left, area.Top, 0x00CC0020u | 0x40000000u))
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                    }
                    finally { graphics.ReleaseHdc(dst); }
                }
            }
            finally { ReleaseDC(IntPtr.Zero, source); }
        }
    }

    internal enum Phase { Waiting, Settling, Saved, Covered }
    internal sealed class CaptureUpdate
    {
        internal Phase Phase;
        internal int StableMs;
        internal long Count;
        internal string LastFile;
    }

    internal sealed class CaptureSession
    {
        private readonly Rectangle capture, monitor, inset;
        private readonly IntPtr window;
        private readonly int sensitivity, delay;
        private readonly string directory;
        private readonly IProgress<CaptureUpdate> progress;
        private readonly Stopwatch clock = new Stopwatch();
        private long lastReport = -1000;
        private Phase previous;
        internal long Count { get; private set; }
        internal string LastFile { get; private set; }

        internal CaptureSession(IntPtr window, Rectangle capture, Rectangle monitor,
            int sensitivity, int delay, string directory, IProgress<CaptureUpdate> progress)
        {
            this.window = window;
            this.capture = capture;
            this.monitor = monitor;
            this.sensitivity = sensitivity;
            this.delay = delay;
            this.directory = directory;
            this.progress = progress;
            inset = new Rectangle(monitor.X - capture.X, monitor.Y - capture.Y,
                monitor.Width, monitor.Height);
        }

        private void Notify(Phase phase, int stableMs)
        {
            long now = clock.ElapsedMilliseconds;
            if (phase == previous && phase != Phase.Saved && now - lastReport < 200) return;
            progress.Report(new CaptureUpdate {
                Phase = phase, StableMs = stableMs, Count = Count, LastFile = LastFile
            });
            lastReport = now;
            previous = phase;
        }

        // All GDI and disk I/O happens on this one worker. No unbounded frame queue.
        internal void Run(CancellationToken stop)
        {
            string operation = "无法使用保存目录";
            try
            {
                var sequence = new PngSequence(directory);
                operation = "无法初始化屏幕采集";
                using (var detector = new StabilityDetector(sensitivity, delay))
                using (var live = new Bitmap(monitor.Width, monitor.Height, PixelFormat.Format32bppRgb))
                {
                    clock.Start();
                    long lastObservation = -1;
                    bool covered = false;
                    while (!stop.IsCancellationRequested)
                    {
                        if (Desktop.Covers(window, capture))
                        {
                            if (!covered) detector.ResetCandidate();
                            covered = true;
                            Notify(Phase.Covered, 0);
                            if (stop.WaitHandle.WaitOne(120)) break;
                            continue;
                        }
                        if (covered)
                        {
                            // Let minimize/restore animations finish before reading screen pixels.
                            covered = false;
                            if (stop.WaitHandle.WaitOne(250)) break;
                            if (Desktop.Covers(window, capture)) continue;
                        }
                        long start = clock.ElapsedMilliseconds;
                        operation = "读取监测区域失败";
                        Desktop.Read(monitor, live);
                        long now = clock.ElapsedMilliseconds;
                        if (lastObservation >= 0 && now - lastObservation > 350)
                            detector.ResetCandidate(); // A long gap is not evidence of stability.
                        lastObservation = now;
                        operation = "比较监测画面失败";
                        DetectionState state = detector.Observe(live, now);
                        if (state == DetectionState.Ready && !stop.IsCancellationRequested)
                        {
                            operation = "读取采集区域失败";
                            using (var full = new Bitmap(capture.Width, capture.Height, PixelFormat.Format32bppRgb))
                            {
                                Desktop.Read(capture, full);
                                if (Desktop.Covers(window, capture) || clock.ElapsedMilliseconds - now > 350)
                                {
                                    detector.ResetCandidate();
                                    continue;
                                }
                                // A change between the two BitBlts must invalidate this save.
                                using (Bitmap actual = full.Clone(inset, PixelFormat.Format32bppRgb))
                                {
                                    state = detector.Observe(actual, clock.ElapsedMilliseconds);
                                    if (state == DetectionState.Ready && !stop.IsCancellationRequested)
                                    {
                                        operation = "保存 PNG 失败，请检查目录权限和可用空间";
                                        string path = sequence.Save(full);
                                        Count++;
                                        LastFile = Path.GetFileName(path);
                                        operation = "更新已保存画面失败";
                                        detector.Commit(actual);
                                        Notify(Phase.Saved, delay);
                                    }
                                }
                            }
                        }
                        if (state != DetectionState.Ready)
                            Notify(state == DetectionState.Settling ? Phase.Settling : Phase.Waiting,
                                detector.StableForMilliseconds);
                        int pause = (int)Math.Max(24L, 65L - (clock.ElapsedMilliseconds - start));
                        if (stop.WaitHandle.WaitOne(pause)) break;
                    }
                }
            }
            catch (Exception ex) { throw new InvalidOperationException(operation + "。\r\n" + ex.Message, ex); }
        }
    }
}

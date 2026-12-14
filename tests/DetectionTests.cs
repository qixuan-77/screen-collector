using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using ScreenCollector;

// DEMO: in-memory pixel buffers and virtual timestamps. No live desktop, files or sleeps.
internal static class DetectionTests
{
    private const DetectionState Wait = DetectionState.WaitingForChange;
    private const DetectionState Pending = DetectionState.Settling;
    private const DetectionState Ready = DetectionState.Ready;
    private static int assertions;

    private static void Check(bool ok, string name)
    {
        ++assertions;
        if (!ok) throw new InvalidOperationException(name);
    }

    private static void Expect(StabilityDetector d, Bitmap frame, long time, DetectionState expected)
    {
        DetectionState actual = d.Observe(frame, time);
        Check(actual == expected, String.Format("t={0}: expected {1}, got {2}", time, expected, actual));
    }

    private static Bitmap Solid(int width, int height, int value)
    {
        Bitmap image = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using (Graphics g = Graphics.FromImage(image))
            g.Clear(Color.FromArgb(value, value, value));
        return image;
    }

    private static void Digits(Bitmap frame, string value)
    {
        using (Graphics g = Graphics.FromImage(frame))
        using (Font font = new Font("Arial", 10, FontStyle.Regular, GraphicsUnit.Pixel))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.DrawString(value, font, Brushes.Black, 249, 119);
        }
    }

    private static void Sequence()
    {
        using (Bitmap frame = Solid(641, 357, 255))
        using (StabilityDetector d = new StabilityDetector(55, 500))
        {
            Digits(frame, "12");
            Expect(d, frame, 0, Pending);
            Expect(d, frame, 499, Pending);
            Expect(d, frame, 500, Ready);
            d.Commit(frame);
            for (int time = 550; time <= 10500; time += 50)
                Expect(d, frame, time, Wait);

            Digits(frame, "13");
            Expect(d, frame, 11000, Pending);
            Expect(d, frame, 11499, Pending);
            Expect(d, frame, 11500, Ready);
            Expect(d, frame, 11501, Ready); // A failed write never updates the saved reference.
            d.Commit(frame);
            Expect(d, frame, 11999, Wait);
            Digits(frame, "12");
            Expect(d, frame, 12000, Pending);
            Expect(d, frame, 12500, Ready);
            d.Commit(frame);
            Digits(frame, "13");
            Expect(d, frame, 13000, Pending);
            Digits(frame, "12");
            Expect(d, frame, 13499, Wait);
            Expect(d, frame, 14000, Wait);
            Digits(frame, "14");
            Expect(d, frame, 14100, Pending);
            Expect(d, frame, 14600, Ready);
            Digits(frame, "15"); // Inner pixels changed in the actual full-size screenshot.
            Expect(d, frame, 14601, Pending);
            Expect(d, frame, 15101, Ready);
            d.ResetCandidate();
            Check(d.StableForMilliseconds == 0, "ResetCandidate must clear elapsed time");
            Expect(d, frame, 18000, Pending);
            Digits(frame, "12");
            Expect(d, frame, 19000, Wait);
        }
        Console.WriteLine("PASS 10px digits, reused buffer, 10s, 12-13-12, transient return, no commit, recheck, reset");
    }

    private static void Motion()
    {
        using (StabilityDetector d = new StabilityDetector(55, 750))
        using (Bitmap frame = Solid(19, 17, 0))
        {
            for (int i = 0; i <= 100; ++i)
            {
                using (Graphics g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.Black);
                    g.FillRectangle(Brushes.White, i % 15, 3, 4, 8);
                }
                Expect(d, frame, 50 * i, Pending);
                Check(d.StableForMilliseconds == 0, "Moving shape should restart timer");
            }
            Expect(d, frame, 5749, Pending);
            Expect(d, frame, 5750, Ready);
        }
        using (StabilityDetector d = new StabilityDetector(55, 500))
        {
            // Each adjacent pair differs by less than the threshold, entire ramp differs by more.
            for (int i = 0; i < 20; ++i)
                using (Bitmap ramp = Solid(13, 11, i * 10))
                    Expect(d, ramp, 100 * i, Pending);
        }
        using (StabilityDetector d = new StabilityDetector(55, 500))
        using (Bitmap mid = Solid(17, 19, 128))
        using (Bitmap low = Solid(17, 19, 108))
        using (Bitmap high = Solid(17, 19, 148))
        {
            Expect(d, mid, 0, Pending);
            Expect(d, low, 250, Pending);
            Expect(d, high, 500, Pending);
            Expect(d, high, 1000, Ready);
            d.Commit(high);
            Expect(d, mid, 1100, Wait);
            Expect(d, low, 1200, Pending);
        }
        Console.WriteLine("PASS continuous motion, custom delay, slow drift, oscillation");
    }

    private static Bitmap Noise(int width, int height, int seed)
    {
        Random random = new Random(seed);
        Bitmap b = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        int[] data = new int[width * height];
        for (int i = 0; i < data.Length; ++i)
            data[i] = (random.Next(256) << 24) | (random.Next(116, 141) << 16) |
                (random.Next(116, 141) << 8) | random.Next(116, 141);
        BitmapData locked = b.LockBits(new Rectangle(0, 0, width, height),
            ImageLockMode.WriteOnly, b.PixelFormat);
        try { Marshal.Copy(data, 0, locked.Scan0, data.Length); }
        finally { b.UnlockBits(locked); }
        return b;
    }

    private static void Sensitivity()
    {
        using (StabilityDetector d = new StabilityDetector(55, 500))
        {
            using (Bitmap initial = Noise(641, 57, 0)) d.Commit(initial);
            for (int i = 1; i <= 40; ++i)
                using (Bitmap noisy = Noise(641, 57, i)) Expect(d, noisy, i * 50, Wait);
        }
        using (Bitmap reference = Solid(19, 19, 100))
        using (Bitmap frame = Solid(19, 19, 100))
        using (StabilityDetector d = new StabilityDetector(55, 500))
        using (StabilityDetector low = new StabilityDetector(1, 500))
        using (StabilityDetector high = new StabilityDetector(100, 500))
        {
            d.Commit(reference);
            low.Commit(reference);
            high.Commit(reference);
            frame.SetPixel(18, 18, Color.White);
            Expect(d, frame, 0, Wait);
            for (int x = 14; x < 18; ++x) frame.SetPixel(x, 18, Color.Blue);
            Expect(d, frame, 100, Pending); // Five strong pixels straddle a cell boundary.
            Expect(low, frame, 100, Wait);
            using (Graphics g = Graphics.FromImage(frame))
                g.Clear(Color.FromArgb(100, 100, 111));
            Expect(d, frame, 200, Wait);
            Expect(high, frame, 200, Pending);
            bool rejected = false;
            try { using (Bitmap resized = Solid(18, 19, 100)) d.Observe(resized, 300); }
            catch (ArgumentException) { rejected = true; }
            Check(rejected, "Frame size changed without rejection");
        }
        using (StabilityDetector d = new StabilityDetector(55, 500))
        using (Bitmap tiny = Solid(1, 1, 40))
        {
            d.Commit(tiny);
            tiny.SetPixel(0, 0, Color.White);
            Expect(d, tiny, 0, Pending);
            Expect(d, tiny, 500, Ready);
        }
        Console.WriteLine("PASS +/-12 RGB jitter, random alpha, single speck, small detail, last column/row, sensitivity, size");
    }

    private static void Benchmark(int width, int height, int count)
    {
        using (Bitmap reference = Noise(width, height, 0))
        using (Bitmap noisy = Noise(width, height, 1))
        using (StabilityDetector d = new StabilityDetector(55, 500))
        {
            d.Commit(reference);
            Expect(d, noisy, 0, Wait);
            foreach (Bitmap frame in new[] { reference, noisy })
            {
                Stopwatch clock = Stopwatch.StartNew();
                for (int i = 0; i < count; ++i) d.Observe(frame, i * 50);
                clock.Stop();
                Console.WriteLine("DEMO {0}x{1} {2}: {3:F3} ms/Observe ({4} iterations)",
                    width, height, frame == reference ? "same " : "noise",
                    clock.Elapsed.TotalMilliseconds / count, count);
            }
        }
    }

    // Independent, slow reference for default sensitivity, including partial windows.
    private static bool ExpectedChange(Bitmap a, Bitmap b)
    {
        for (int y = 0; y < a.Height; y += 4)
        for (int x = 0; x < a.Width; x += 4)
        {
            int score = 0;
            for (int py = y; py < Math.Min(y + 8, a.Height); ++py)
            for (int px = x; px < Math.Min(x + 8, a.Width); ++px)
            {
                Color first = a.GetPixel(px, py), second = b.GetPixel(px, py);
                int max = Math.Max(Math.Abs(first.R - second.R),
                    Math.Max(Math.Abs(first.G - second.G), Math.Abs(first.B - second.B)));
                if (max > 60) score += 3;
                else if (max > 24) score += 1;
            }
            if (score >= Math.Min(15, a.Width * a.Height)) return true;
        }
        return false;
    }

    private static void ReferenceComparison()
    {
        Random random = new Random(42);
        int[] deltas = { -100, -61, -60, -25, -24, 0, 24, 25, 60, 61, 100 };
        for (int i = 0; i < 300; ++i)
        {
            int width = random.Next(1, 28), height = random.Next(1, 22);
            using (StabilityDetector d = new StabilityDetector(55, 500))
            using (Bitmap first = Solid(width, height, 128))
            using (Bitmap second = Solid(width, height, 128))
            {
                int count = random.Next(1, 1 + width * height / 2);
                for (int j = 0; j < count; ++j)
                {
                    int channel = random.Next(3);
                    int value = 128 + deltas[random.Next(deltas.Length)];
                    second.SetPixel(random.Next(width), random.Next(height), Color.FromArgb(
                        channel == 0 ? value : 128, channel == 1 ? value : 128, channel == 2 ? value : 128));
                }
                d.Commit(first);
                Expect(d, second, i, ExpectedChange(first, second) ? Pending : Wait);
            }
        }
        Console.WriteLine("PASS 300 randomized comparisons with independent GetPixel reference");
    }

    public static void Main()
    {
        Console.WriteLine("DEMO - synthetic monitor-only bitmaps and virtual timestamps");
        Sequence();
        Motion();
        Sensitivity();
        ReferenceComparison();
        Console.WriteLine("PASS {0} checks", assertions);
        Benchmark(320, 100, 300);
        Benchmark(640, 360, 50);
        Benchmark(1920, 1080, 10);
    }
}

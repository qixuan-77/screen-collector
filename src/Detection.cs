using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ScreenCollector
{
    internal enum DetectionState { WaitingForChange, Settling, Ready }

    // 由采集线程独占。调用方只传内框位图，可在方法返回后立即复用。
    internal sealed class StabilityDetector : IDisposable
    {
        private readonly int waitMilliseconds;
        private readonly int weakThreshold, strongThreshold, windowScore;
        private int width, height;
        private int[] saved, candidate, previous, cellRow;
        private bool hasSaved, hasCandidate, hasPrevious, disposed;
        private long candidateSince;

        internal int StableForMilliseconds { get; private set; }

        internal StabilityDetector(int sensitivity, int stableMilliseconds)
        {
            if (sensitivity < 1 || sensitivity > 100)
                throw new ArgumentOutOfRangeException("sensitivity");
            if (stableMilliseconds <= 0)
                throw new ArgumentOutOfRangeException("stableMilliseconds");

            waitMilliseconds = stableMilliseconds;
            // 灵敏度 1 / 55 / 100 时的参数以整数线性插值。等于阈值仍视为噪声。
            weakThreshold = Interpolate(sensitivity, 56, 24, 5);
            strongThreshold = Interpolate(sensitivity, 132, 60, 13);
            windowScore = Interpolate(sensitivity, 39, 15, 6);
        }

        private static int Interpolate(int sensitivity, int low, int normal, int high)
        {
            return sensitivity <= 55
                ? normal + ((55 - sensitivity) * (low - normal) + 27) / 54
                : normal - ((sensitivity - 55) * (normal - high) + 22) / 45;
        }

        internal void ResetCandidate()
        {
            hasCandidate = hasPrevious = false;
            StableForMilliseconds = 0;
        }

        internal DetectionState Observe(Bitmap monitor, long elapsedMilliseconds)
        {
            BitmapData pixels = LockMonitor(monitor);
            try
            {
                // 先判断是否回到了上一次成功写盘的画面，避免短暂闪烁导致重复保存。
                if (hasSaved && !Changed(pixels, saved))
                {
                    ResetCandidate();
                    return DetectionState.WaitingForChange;
                }

                // 固定候选锚点防止慢变累积漏检。另比相邻帧，避免围绕锚点往复变化。
                if (!hasCandidate || Changed(pixels, candidate) ||
                    (hasPrevious && Changed(pixels, previous)))
                {
                    CopyPixels(pixels, ref candidate);
                    hasCandidate = true;
                    hasPrevious = false;
                    candidateSince = elapsedMilliseconds;
                }
                else
                {
                    CopyPixels(pixels, ref previous);
                    hasPrevious = true;
                }

                StableForMilliseconds = (int)Math.Min(waitMilliseconds,
                    Math.Max(0L, elapsedMilliseconds - candidateSince));
                return StableForMilliseconds == waitMilliseconds
                    ? DetectionState.Ready : DetectionState.Settling;
            }
            finally { monitor.UnlockBits(pixels); }
        }

        // 仅在实际文件保存成功后调用。提交截图内的真实像素，与候选锚点分离。
        internal void Commit(Bitmap monitor)
        {
            BitmapData pixels = LockMonitor(monitor);
            try
            {
                CopyPixels(pixels, ref saved);
                hasSaved = true;
                ResetCandidate();
            }
            finally { monitor.UnlockBits(pixels); }
        }

        private BitmapData LockMonitor(Bitmap monitor)
        {
            if (disposed) throw new ObjectDisposedException("StabilityDetector");
            if (monitor == null) throw new ArgumentNullException("monitor");
            PixelFormat format = monitor.PixelFormat;
            if (format != PixelFormat.Format32bppRgb && format != PixelFormat.Format32bppArgb)
                throw new ArgumentException("监测图像必须采用 32 位 RGB 或 ARGB 格式。", "monitor");
            if (width == 0)
            {
                width = monitor.Width;
                height = monitor.Height;
                cellRow = new int[(width + 3) / 4];
            }
            else if (width != monitor.Width || height != monitor.Height)
                throw new ArgumentException("采集期间监测区域的尺寸发生了变化。", "monitor");
            return monitor.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, format);
        }

        private void CopyPixels(BitmapData source, ref int[] target)
        {
            if (target == null) target = new int[checked(width * height)];
            if (source.Stride == width * 4)
                Marshal.Copy(source.Scan0, target, 0, target.Length);
            else
                for (int y = 0; y < height; ++y)
                    Marshal.Copy(IntPtr.Add(source.Scan0, y * source.Stride), target, y * width, width);
        }

        // 每个像素仅计分一次。相邻 2×2 个 4×4 单元形成 8×8 窗口，步长为 4。
        // 保留右下方不满 4 像素的尾块。任何窗口达到分数就结束本次比较。
        private unsafe bool Changed(BitmapData live, int[] reference)
        {
            int limit = Math.Min(windowScore, reference.Length);
            int weak = weakThreshold, strong = strongThreshold;
            Array.Clear(cellRow, 0, cellRow.Length);
            fixed (int* baseline = reference)
            {
                for (int y = 0; y < height; y += 4)
                {
                    int bottom = Math.Min(y + 4, height);
                    int leftPair = 0;
                    for (int x = 0; x < width; x += 4)
                    {
                        int score = 0, right = Math.Min(x + 4, width);
                        for (int row = y; row < bottom; ++row)
                        {
                            int* current = (int*)((byte*)live.Scan0 + row * live.Stride);
                            int* anchor = baseline + row * width;
                            for (int col = x; col < right; ++col)
                            {
                                int a = current[col], b = anchor[col];
                                if (a == b) continue;
                                // 不比较 alpha，屏幕采集缓冲区的高字节可能无定义。
                                int blue = (a & 255) - (b & 255);
                                int green = ((a >> 8) & 255) - ((b >> 8) & 255);
                                int red = ((a >> 16) & 255) - ((b >> 16) & 255);
                                // 任一通道超出 [-weak, weak] 时，下列六个值中至少一个带负号。
                                // 先快速跳过压缩噪声，避免为每个像素计算三次绝对值。
                                if (((weak + red) | (weak - red) | (weak + green) | (weak - green) |
                                     (weak + blue) | (weak - blue)) >= 0) continue;
                                score += Math.Abs(red) > strong || Math.Abs(green) > strong ||
                                    Math.Abs(blue) > strong ? 3 : 1;
                            }
                        }
                        int pair = score + cellRow[x / 4];
                        if (leftPair + pair >= limit) return true;
                        cellRow[x / 4] = score;
                        leftPair = pair;
                    }
                }
            }
            return false;
        }

        public void Dispose()
        {
            saved = candidate = previous = cellRow = null;
            disposed = true;
        }
    }
}

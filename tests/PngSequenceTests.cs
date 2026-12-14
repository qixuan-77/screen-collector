using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;

namespace ScreenCollector
{
    internal static class PngSequenceTests
    {
        private static void Check(bool result, string name)
        {
            if (!result) throw new Exception("FAIL " + name);
            Console.WriteLine("PASS " + name);
        }

        private static Bitmap MakeImage(int id)
        {
            var image = new Bitmap(53, 29, PixelFormat.Format32bppRgb);
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                    image.SetPixel(x, y, Color.FromArgb(x * 4, y * 8, id));
            return image;
        }

        private static bool SamePixels(string path, Bitmap expected)
        {
            using (var actual = new Bitmap(path))
            {
                if (actual.RawFormat.Guid != ImageFormat.Png.Guid || actual.Size != expected.Size)
                    return false;
                for (int y = 0; y < expected.Height; y++)
                    for (int x = 0; x < expected.Width; x++)
                        if (actual.GetPixel(x, y).ToArgb() != expected.GetPixel(x, y).ToArgb())
                            return false;
                return true;
            }
        }

        private static void TestConcurrentWriters(string folder)
        {
            const int count = 8;
            var writers = new PngSequence[count];
            var names = new string[count];
            for (int i = 0; i < count; i++) writers[i] = new PngSequence(folder);
            Parallel.For(0, count, delegate(int index)
            {
                using (Bitmap image = MakeImage(index)) names[index] = writers[index].Save(image);
            });
            for (int i = 0; i < count; i++)
            {
                using (Bitmap image = MakeImage(i))
                    if (!SamePixels(names[i], image)) throw new Exception("Wrong image for " + i);
                if (!File.Exists(Path.Combine(folder, (i + 1).ToString("D6") + ".png")))
                    throw new Exception("Number skipped");
            }
            Check(Directory.GetFiles(folder).Length == count, "8 writers with stale initial scans");
        }

        private static void Main()
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "run-" + Guid.NewGuid().ToString("N"));
            Console.WriteLine("DEMO " + root);
            using (Bitmap image = MakeImage(55))
            {
                var writer = new PngSequence(root);
                string first = writer.Save(image);
                Check(first == Path.Combine(root, "000001.png"), "first name and absolute path");
                Check(SamePixels(first, image), "PNG format, exact size, RGB values and opacity");
                string occupied = Path.Combine(root, "000002.png");
                File.WriteAllText(occupied, "original");
                Check(Path.GetFileName(writer.Save(image)) == "000003.png" &&
                    File.ReadAllText(occupied) == "original", "late name collision");
                File.WriteAllText(Path.Combine(root, "0000999999.PnG"), "old");
                File.WriteAllText(Path.Combine(root, "2000000.png.bak"), "ignored");
                File.WriteAllText(Path.Combine(root, "-3000000.png"), "ignored");
                Check(Path.GetFileName(new PngSequence(root).Save(image)) == "1000000.png",
                    "restart, case, leading zeroes, extension, carry");
                File.WriteAllText(Path.Combine(root, "99999999999999999999.png"), "old");
                Check(Path.GetFileName(new PngSequence(root).Save(image)) == "100000000000000000000.png",
                    "large numbers without overflow");
                bool rejected = false;
                try { new PngSequence(occupied); }
                catch (IOException) { rejected = true; }
                Check(rejected && File.ReadAllText(occupied) == "original", "file cannot serve as directory");

                string invalid = Path.Combine(root, "invalid");
                var retry = new PngSequence(invalid);
                Bitmap disposed = MakeImage(1);
                disposed.Dispose();
                bool failed = false;
                try { retry.Save(disposed); }
                catch (Exception) { failed = true; }
                Check(failed && Directory.GetFiles(invalid).Length == 0 &&
                    Path.GetFileName(retry.Save(image)) == "000001.png", "failed encode, cleanup and retry");
            }
            TestConcurrentWriters(Path.Combine(root, "concurrent"));
        }
    }
}

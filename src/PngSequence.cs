using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace ScreenCollector
{
    // One instance per capture worker. Other instances may target the same directory.
    internal sealed class PngSequence
    {
        private readonly string directory;
        private string lastNumber;

        internal PngSequence(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("请选择保存目录。");
            this.directory = Path.GetFullPath(directory);
            Directory.CreateDirectory(this.directory);
            // Check creation and deletion rights before the first stable frame.
            using (var probe = new FileStream(TemporaryPath(), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose))
            {
                probe.WriteByte(0);
            }

            lastNumber = "000000";
            foreach (string file in Directory.EnumerateFiles(this.directory))
            {
                if (!String.Equals(Path.GetExtension(file), ".png", StringComparison.OrdinalIgnoreCase))
                    continue;
                string number = Path.GetFileNameWithoutExtension(file);
                if (number.Length == 0 || !IsDecimal(number)) continue;
                number = number.TrimStart('0').PadLeft(6, '0');
                if (number.Length > lastNumber.Length ||
                    (number.Length == lastNumber.Length && String.CompareOrdinal(number, lastNumber) > 0))
                    lastNumber = number;
            }
        }

        private string TemporaryPath()
        {
            return Path.Combine(directory, "frame-" + Path.GetRandomFileName() + ".tmp");
        }

        private static bool IsDecimal(string value)
        {
            foreach (char c in value)
                if (c < '0' || c > '9') return false;
            return true;
        }

        // Numeric names from other programs can exceed the range of a long.
        private static string NextNumber(string previous)
        {
            char[] digits = previous.ToCharArray();
            for (int i = digits.Length - 1; i >= 0; i--)
            {
                if (digits[i] != '9')
                {
                    digits[i]++;
                    return new string(digits);
                }
                digits[i] = '0';
            }
            return "1" + new string(digits);
        }

        internal string Save(Bitmap frame)
        {
            if (frame == null) throw new ArgumentNullException("frame");
            string temporary = TemporaryPath();
            bool ownsTemporary = false;
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemporary = true;
                    frame.Save(output, ImageFormat.Png);
                    output.Flush(true);
                }
                // In the same directory, File.Move publishes the completed PNG without
                // replacing a file created by another instance since the initial scan.
                string number = lastNumber;
                while (true)
                {
                    number = NextNumber(number);
                    string destination = Path.Combine(directory, number + ".png");
                    try { File.Move(temporary, destination); }
                    catch (IOException)
                    {
                        if (File.Exists(destination) || Directory.Exists(destination)) continue;
                        throw;
                    }
                    ownsTemporary = false;
                    lastNumber = number;
                    return destination;
                }
            }
            finally
            {
                if (ownsTemporary)
                {
                    // Preserve the original encoding or storage error for the caller.
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}

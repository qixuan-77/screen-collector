using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Test fixture only. Write a single indexed MJPEG stream, then play from the actual AVI file.
internal sealed class DemoVideo : IDisposable
{
    internal const int Fps = 24;
    internal const int FrameCount = 2 * Fps + 6 + Fps + 3 * Fps / 2;
    private const int Width = 512, Height = 288, BufferSize = Width * Height * 3;
    private const int VideoStream = 0x73646976; // vids
    private IntPtr stream, reader;
    private bool initialized;
    internal string Decoder { get { return reader != IntPtr.Zero ? "VfW MJPEG" : "VfW stream + GDI+ JPEG"; } }

    internal DemoVideo(string path)
    {
        WriteVideo(path);
        AVIFileInit();
        initialized = true;
        try
        {
            int result = AVIStreamOpenFromFileW(out stream, path, VideoStream, 0, 0x20, IntPtr.Zero);
            if (result != 0) Marshal.ThrowExceptionForHR(result);
            if (AVIStreamLength(stream) != FrameCount)
                throw new InvalidDataException("Unexpected AVI stream length.");
            var target = new BitmapHeader { Size = 40, Width = Width, Height = Height,
                Planes = 1, BitCount = 24, ImageSize = BufferSize };
            // Request a bottom-up, uncompressed 24-bit Windows DIB.
            reader = AVIStreamGetFrameOpen(stream, ref target);
        }
        catch { Dispose(); throw; }
    }

    internal static int ValueAt(int frameIndex)
    {
        if (frameIndex < 2 * Fps) return 12;
        if (frameIndex < 2 * Fps + 6) return 99;
        if (frameIndex < 3 * Fps + 6) return 13;
        return 12;
    }

    private static void Tag(BinaryWriter output, string code)
    {
        output.Write(Encoding.ASCII.GetBytes(code));
    }

    private static long BeginList(BinaryWriter output, string type)
    {
        Tag(output, type == "AVI " ? "RIFF" : "LIST");
        output.Write(0);
        long start = output.BaseStream.Position;
        Tag(output, type);
        return start;
    }

    private static void EndList(BinaryWriter output, long start)
    {
        long end = output.BaseStream.Position;
        output.BaseStream.Position = start - 4;
        output.Write(checked((int)(end - start)));
        output.BaseStream.Position = end;
    }

    private static void WriteVideo(string path)
    {
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var output = new BinaryWriter(file))
        {
            long movie = BeginList(output, "AVI ");
            long header = BeginList(output, "hdrl");
            Tag(output, "avih");
            output.Write(56);
            foreach (int v in new[] { 1000000 / Fps, BufferSize * Fps, 0, 0x10, FrameCount,
                0, 1, BufferSize, Width, Height, 0, 0, 0, 0 }) output.Write(v);
            long track = BeginList(output, "strl");
            Tag(output, "strh");
            output.Write(56);
            Tag(output, "vids");
            Tag(output, "MJPG");
            foreach (int v in new[] { 0, 0, 0, 1, Fps, 0, FrameCount, BufferSize, -1, 0 })
                output.Write(v);
            output.Write(0);
            output.Write((short)Width);
            output.Write((short)Height);
            Tag(output, "strf");
            output.Write(40);
            output.Write(40);
            output.Write(Width);
            output.Write(Height);
            output.Write((short)1);
            output.Write((short)24);
            Tag(output, "MJPG");
            output.Write(BufferSize);
            for (int i = 0; i < 4; ++i) output.Write(0);
            EndList(output, track);
            EndList(output, header);

            long data = BeginList(output, "movi");
            var offsets = new int[FrameCount];
            var sizes = new int[FrameCount];
            for (int i = 0; i < FrameCount; ++i)
            using (Bitmap image = DemoSurface.Render(ValueAt(i), i % Fps))
            using (var jpeg = new MemoryStream())
            {
                image.Save(jpeg, ImageFormat.Jpeg);
                offsets[i] = checked((int)(file.Position - data));
                sizes[i] = checked((int)jpeg.Length);
                Tag(output, "00dc");
                output.Write(sizes[i]);
                output.Write(jpeg.GetBuffer(), 0, sizes[i]);
                if ((sizes[i] & 1) != 0) output.Write((byte)0);
            }
            EndList(output, data);
            Tag(output, "idx1");
            output.Write(16 * FrameCount);
            for (int i = 0; i < FrameCount; ++i)
            {
                Tag(output, "00dc");
                output.Write(0x10); // Every MJPEG frame is a key frame.
                output.Write(offsets[i]);
                output.Write(sizes[i]);
            }
            EndList(output, movie);
        }
    }

    internal Bitmap Read(int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= FrameCount) throw new ArgumentOutOfRangeException("frameIndex");
        if (!initialized) throw new ObjectDisposedException("DemoVideo");
        if (reader != IntPtr.Zero)
        {
            IntPtr address = AVIStreamGetFrame(reader, frameIndex);
            if (address == IntPtr.Zero) throw new InvalidDataException("Failed to decode MJPEG frame.");
            var info = (BitmapHeader)Marshal.PtrToStructure(address, typeof(BitmapHeader));
            if (info.Size != 40 || info.BitCount != 24 || info.Compression != 0 ||
                info.Width != Width || info.Height != Height || info.ColorsUsed != 0)
                throw new InvalidDataException("Unexpected decoded DIB format.");
            // Copy out of the codec's buffer before the next AVIStreamGetFrame call.
            int pitch = Width * 3;
            IntPtr top = IntPtr.Add(address, info.Size + (Height - 1) * pitch);
            using (var view = new Bitmap(Width, Height, -pitch, PixelFormat.Format24bppRgb, top))
                return new Bitmap(view);
        }
        // Windows installations without a VfW MJPG decoder can use the system JPEG decoder.
        int bytes, samples;
        byte[] buffer = new byte[BufferSize];
        int status = AVIStreamRead(stream, frameIndex, 1, buffer, buffer.Length, out bytes, out samples);
        if (status != 0) Marshal.ThrowExceptionForHR(status);
        if (samples != 1 || bytes < 4 || bytes > buffer.Length)
            throw new InvalidDataException("Missing JPEG in AVI.");
        using (var jpeg = new MemoryStream(buffer, 0, bytes, false))
        using (var decoded = new Bitmap(jpeg))
            return new Bitmap(decoded);
    }

    public void Dispose()
    {
        if (!initialized) return;
        if (reader != IntPtr.Zero) AVIStreamGetFrameClose(reader);
        if (stream != IntPtr.Zero) AVIStreamRelease(stream);
        AVIFileExit();
        initialized = false;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        internal int Size, Width, Height;
        internal short Planes, BitCount;
        internal int Compression, ImageSize, XPels, YPels, ColorsUsed, ColorsImportant;
    }
    [DllImport("avifil32.dll")] private static extern void AVIFileInit();
    [DllImport("avifil32.dll")] private static extern void AVIFileExit();
    [DllImport("avifil32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern int AVIStreamOpenFromFileW(out IntPtr stream, string path, int type,
        int index, int mode, IntPtr handler);
    [DllImport("avifil32.dll")] private static extern int AVIStreamLength(IntPtr stream);
    [DllImport("avifil32.dll")] private static extern int AVIStreamRelease(IntPtr stream);
    [DllImport("avifil32.dll")] private static extern int AVIStreamRead(IntPtr stream, int start,
        int count, [Out] byte[] buffer, int capacity, out int bytes, out int samples);
    [DllImport("avifil32.dll")] private static extern IntPtr AVIStreamGetFrameOpen(IntPtr stream, ref BitmapHeader target);
    [DllImport("avifil32.dll")] private static extern IntPtr AVIStreamGetFrame(IntPtr reader, int index);
    [DllImport("avifil32.dll")] private static extern int AVIStreamGetFrameClose(IntPtr reader);
}

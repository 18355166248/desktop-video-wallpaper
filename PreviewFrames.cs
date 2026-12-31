using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal sealed class PreviewFrames : IDisposable
{
    private readonly VideoStream decoder;
    private readonly Stopwatch idle = Stopwatch.StartNew();
    private readonly Size size;
    private Bitmap frame;

    internal PreviewFrames(string path, Size output)
    {
        size = output;
        decoder = new VideoStream(MediaTools.LocalFile(path), size, false, delegate {});
    }

    internal Bitmap Next()
    {
        byte[] data = decoder.NextFrame();
        if (data == null)
        {
            if (idle.Elapsed.TotalSeconds >= 12) throw new TimeoutException("视频预览超时，请重试。");
            return null;
        }
        idle.Restart();
        if (frame == null) frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb);
        var bits = frame.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly, frame.PixelFormat);
        try { Marshal.Copy(data, 0, bits.Scan0, data.Length); }
        finally { frame.UnlockBits(bits); }
        return frame;
    }

    public void Dispose()
    {
        decoder.Dispose();
        if (frame != null) frame.Dispose();
    }
}

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed class VideoStream : IDisposable
{
    private readonly object sync = new object();
    private readonly Process decoder = new Process();
    private readonly SafeFileHandle job;
    private readonly Thread reader;
    private readonly Action notify;
    private readonly bool single;
    private readonly ManualResetEvent interrupt = new ManualResetEvent(false);
    public const int FrameRate = 24;
    private volatile bool closing;
    private volatile bool ended;
    private bool started, pending;
    private byte[] filling, queued, displayed;

    public VideoStream(string file, Size size, bool still, Action onFrame)
    {
        notify = onFrame;
        single = still;
        int bytes = checked(size.Width * size.Height * 4);
        filling = new byte[bytes];
        if (!single)
        {
            queued = new byte[bytes];
            displayed = new byte[bytes];
        }
        string dimensions = size.Width + ":" + size.Height;
        string filters = (single ? "" : "fps=" + FrameRate + ",") + "scale=" + dimensions +
            ":force_original_aspect_ratio=increase:reset_sar=1:flags=bilinear,crop=" + dimensions;
        decoder.StartInfo = new ProcessStartInfo {
            FileName = MediaTools.Find("ffmpeg.exe"),
            Arguments = "-hide_banner -loglevel error -nostdin -filter_threads 3 -threads 3 " +
                (single ? "" : "-stream_loop -1 ") + "-protocol_whitelist file -format_whitelist " + MediaTools.Formats + " -i \"" + file + "\" " +
                "-map 0:V:0 -an -sn -dn -vf " + filters +
                (single ? " -frames:v 1" : "") + " -threads 1 -pix_fmt bgr0 -f rawvideo pipe:1",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        reader = new Thread(ReadFrames) { IsBackground = true, Name = "Video frames" };
        job = CreateJobObject(IntPtr.Zero, null);
        try
        {
            JobLimits limits = new JobLimits { LimitFlags = 0x2000 };
            if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits)))
                throw new InvalidOperationException("无法建立播放进程的清理机制。");
            started = decoder.Start();
            if (!started || !AssignProcessToJobObject(job, decoder.Handle))
                throw new InvalidOperationException("无法管理 FFmpeg 进程，已取消播放。");
            reader.Start();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void ReadFrames()
    {
        try
        {
            Stream pipe = decoder.StandardOutput.BaseStream;
            var clock = new Stopwatch();
            double due = 0;
            const double period = 1000.0 / FrameRate;
            while (!closing)
            {
                int offset = 0;
                while (offset < filling.Length)
                {
                    int count = pipe.Read(filling, offset, filling.Length - offset);
                    if (count == 0 || closing) return;
                    offset += count;
                }
                if (!clock.IsRunning) clock.Start();
                double wait = due - clock.Elapsed.TotalMilliseconds;
                if (wait > 0 && interrupt.WaitOne((int)Math.Round(wait))) return;
                due = Math.Max(due + period, clock.Elapsed.TotalMilliseconds + period * 0.5);
                bool signal;
                lock (sync)
                {
                    byte[] spare = queued;
                    queued = filling;
                    filling = spare;
                    signal = !pending;
                    pending = true;
                }
                if (signal && !closing) notify();
                if (single) return;
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally { ended = true; }
    }

    public byte[] NextFrame()
    {
        lock (sync)
        {
            if (!pending)
            {
                if (ended) throw new InvalidDataException("无法继续解码，请检查文件是否损坏或格式是否受支持。");
                return null;
            }
            byte[] spare = displayed;
            displayed = queued;
            queued = spare;
            pending = false;
            return displayed;
        }
    }

    public void Dispose()
    {
        if (closing) return;
        closing = true;
        interrupt.Set();
        job.Dispose();
        try
        {
            if (started && !decoder.WaitForExit(500))
            {
                if (!decoder.HasExited) decoder.Kill();
                decoder.WaitForExit(1500);
            }
        }
        catch (InvalidOperationException) { }
        finally
        {
            if (!reader.IsAlive || reader.Join(1500)) interrupt.Dispose();
            decoder.Dispose();
        }
    }

    // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION，关闭最后一个句柄时终止本实例的解码器。
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct JobLimits { [FieldOffset(16)] public uint LimitFlags; }

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
    [DllImport("kernel32")]
    private static extern bool SetInformationJobObject(SafeFileHandle handle, int type, ref JobLimits limits, int size);
    [DllImport("kernel32")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle handle, IntPtr process);
}

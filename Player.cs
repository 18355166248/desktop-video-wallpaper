using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

internal sealed class Player : IDisposable
{
    private readonly Action notify;
    private readonly Stopwatch wait = new Stopwatch(), idle = new Stopwatch(), sampling = new Stopwatch();
    private VideoStream current, next;
    private DesktopLayer layer;
    private Rectangle screen;
    private int frames;
    public Wallpaper Active { get; private set; }
    public Wallpaper Loading { get; private set; }
    public double Rate { get; private set; }
    public Size Output { get { return screen.Size; } }
    public long Drawn { get; private set; }

    public Player(Action ready) { notify = ready; }

    public void Select(Wallpaper item)
    {
        CancelNext();
        if (item == Active) return;
        string path = MediaTools.LocalFile(item.Path);
        if (layer == null) screen = Screen.PrimaryScreen.Bounds;
        next = new VideoStream(path, screen.Size, item.IsImage, notify);
        Loading = item;
        wait.Restart();
    }

    internal void CancelNext()
    {
        if (next != null) next.Dispose();
        next = null;
        Loading = null;
    }

    public void Update(bool check)
    {
        if (layer != null && check && !layer.IsIntact())
        {
            Stop();
            throw new InvalidOperationException("主屏或桌面层级已变化，请重新播放。");
        }
        if (next != null)
        {
            try
            {
                byte[] first = next.NextFrame();
                if (first != null)
                {
                    if (layer == null) layer = new DesktopLayer(screen, screen.Size);
                    layer.Present(first, Loading.IsImage);
                    if (current != null) current.Dispose();
                    Active = Loading;
                    current = Active.IsImage ? null : next;
                    if (Active.IsImage) next.Dispose();
                    next = null;
                    Loading = null;
                    Rate = frames = 0;
                    Drawn = 1;
                    idle.Restart();
                    sampling.Restart();
                    return;
                }
                if (wait.Elapsed.TotalSeconds > 12) throw new TimeoutException("加载壁纸超时。");
            }
            catch
            {
                CancelNext();
                if (Active == null) Stop();
                throw;
            }
        }
        if (current == null) return;
        try
        {
            byte[] frame = current.NextFrame();
            if (frame != null)
            {
                layer.Present(frame, false);
                idle.Restart();
                frames++;
                Drawn++;
            }
            if (idle.Elapsed.TotalSeconds > 12) throw new TimeoutException("视频读取超时。");
            if (sampling.Elapsed.TotalSeconds >= 2)
            {
                Rate = frames / sampling.Elapsed.TotalSeconds;
                frames = 0;
                sampling.Restart();
            }
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        CancelNext();
        if (layer != null) layer.Dispose();
        layer = null;
        if (current != null) current.Dispose();
        current = null;
        Active = null;
        Rate = 0;
    }

    public void Dispose() { Stop(); }
}

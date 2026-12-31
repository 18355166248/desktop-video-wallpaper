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
    private int frames, retry;
    internal bool Recovering { get { return retry > 0; } }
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
        Load(item);
    }

    private void Load(Wallpaper item)
    {
        string path = MediaTools.LocalFile(item.Path);
        if (layer == null) screen = Screen.PrimaryScreen.Bounds;
        next = new VideoStream(path, screen.Size, item.IsImage, notify);
        Loading = item;
        wait.Restart();
    }

    internal void CancelNext()
    {
        if (next != null) next.Dispose();
        if (Active == null && layer != null)
        {
            layer.Dispose();
            layer = null;
        }
        next = null;
        Loading = null;
        retry = 0;
    }

    private void RecoverLayer()
    {
        var item = Loading ?? Active;
        int attempt = retry + 1;
        Stop();
        if (item == null) return;
        if (attempt > 5) throw new InvalidOperationException("未能重新连接主屏，请在桌面就绪后重新应用。");
        Loading = item;
        retry = attempt;
        wait.Restart();
    }

    private void Reconnect()
    {
        if (wait.ElapsedMilliseconds < (1000 << (retry - 1))) return;
        screen = Screen.PrimaryScreen.Bounds;
        // 先确认图标层与背景层已就绪，桌面不可用时不启动解码器。
        try { layer = new DesktopLayer(screen, screen.Size); }
        catch (InvalidOperationException) { RecoverLayer(); return; }
        catch (System.ComponentModel.Win32Exception) { RecoverLayer(); return; }
        try { Load(Loading); }
        catch { Stop(); throw; }
    }

    public void Update(bool check)
    {
        if (layer != null && (check || layer.Handle == IntPtr.Zero) && !layer.IsIntact())
        {
            RecoverLayer();
            return;
        }
        if (Recovering && next == null)
        {
            if (check) Reconnect();
            return;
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
                    retry = 0;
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
                if (layer != null && !layer.IsIntact())
                {
                    RecoverLayer();
                    return;
                }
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
        catch
        {
            if (!layer.IsIntact()) { RecoverLayer(); return; }
            Stop();
            throw;
        }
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

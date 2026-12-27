using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class DesktopLayer : NativeWindow, IDisposable
{
    private const int Child = 0x40000000, Disabled = 0x08000000;
    private const int Layered = 0x80000, Transparent = 0x20, NoActivate = 0x08000000;
    private const int NoRedirectionBitmap = 0x00200000;
    private const int ExStyle = -20, Previous = 3, Next = 2;
    private const int NoFocus = 0x10, Show = 0x40, NoOwnerZOrder = 0x200;
    private readonly IntPtr shell, icons, background;
    private readonly Rectangle screen;
    private readonly Point origin;
    private BitmapInfo header;
    private const int EraseBackground = 0x14, HitTest = 0x84, HitTransparent = -1;
    private bool shown;
    private byte[] still;

    public DesktopLayer(Rectangle bounds, Size frameSize)
    {
        screen = bounds;
        shell = GetShellWindow();
        if (shell == IntPtr.Zero || (GetWindowLong(shell, ExStyle) & NoRedirectionBitmap) == 0)
            throw new InvalidOperationException("当前桌面结构不受支持，未更改桌面。");

        // 仅支持本机的分层桌面，保留 Explorer 已有窗口的父子关系及相对顺序。
        icons = FindWindowEx(shell, IntPtr.Zero, "SHELLDLL_DefView", null);
        background = FindWindowEx(shell, icons, "WorkerW", null);
        if (!ValidShell() || GetWindow(icons, Next) != background)
            throw new InvalidOperationException("未找到相邻的图标层和壁纸层，已取消播放。");

        Point location = bounds.Location;
        if (!ScreenToClient(shell, ref location))
            throw new InvalidOperationException("无法定位主屏。");
        origin = location;
        header = new BitmapInfo {
            Size = 40, Width = frameSize.Width, Height = -frameSize.Height,
            Planes = 1, Bits = 32
        };
        CreateHandle(new CreateParams {
            Parent = shell, Caption = "Skydive.DesktopVideo.Layer",
            Style = Child | Disabled, ExStyle = Layered | Transparent | NoActivate,
            X = origin.X, Y = origin.Y, Width = screen.Width, Height = screen.Height
        });
        try
        {
            if (!SetLayeredWindowAttributes(Handle, 0, 255, 2) ||
                !Place(NoFocus | NoOwnerZOrder) || !IsIntact())
                throw new InvalidOperationException("无法在桌面图标下方安全定位，已取消播放。");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private bool Place(int flags)
    {
        return SetWindowPos(Handle, icons, origin.X, origin.Y, screen.Width, screen.Height, flags);
    }

    private bool ValidShell()
    {
        return shell == GetShellWindow() && icons != IntPtr.Zero && background != IntPtr.Zero &&
            GetParent(icons) == shell && GetParent(background) == shell &&
            (GetWindowLong(icons, ExStyle) & Layered) != 0 &&
            IsWindowVisible(background) && Covers(background, screen) && Covers(icons, screen);
    }

    private static bool Covers(IntPtr window, Rectangle bounds)
    {
        Rect rect;
        return GetWindowRect(window, out rect) && rect.Left <= bounds.Left && rect.Top <= bounds.Top &&
            rect.Right >= bounds.Right && rect.Bottom >= bounds.Bottom;
    }

    public bool IsIntact()
    {
        Rect rect;
        return Handle != IntPtr.Zero && ValidShell() && GetParent(Handle) == shell &&
            GetWindow(Handle, Previous) == icons && GetWindow(Handle, Next) == background &&
            GetWindowRect(Handle, out rect) &&
            Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom) == screen &&
            Screen.PrimaryScreen.Bounds == screen;
    }

    public void Present(byte[] frame, bool keep)
    {
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("桌面窗口已关闭。");
        if (!shown)
        {
            if (!Place(NoFocus | NoOwnerZOrder | Show) || !IsIntact())
                throw new InvalidOperationException("桌面层级已变化，播放已停止。");
            shown = true;
        }
        Draw(frame);
        still = keep ? frame : null;
    }

    private void Draw(byte[] frame)
    {
        IntPtr dc = GetDC(Handle);
        if (dc == IntPtr.Zero)
            throw new InvalidOperationException("无法获取绘图上下文。");
        try
        {
            if (!PaintFrame(dc, frame))
                throw new InvalidOperationException("画面绘制失败。");
        }
        finally { ReleaseDC(Handle, dc); }
    }

    private bool PaintFrame(IntPtr dc, byte[] frame)
    {
        int lines = StretchDIBits(dc, 0, 0, screen.Width, screen.Height, 0, 0, header.Width,
            -header.Height, frame, ref header, 0, 0x00CC0020);
        return lines != 0 && lines != -1;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == EraseBackground || message.Msg == HitTest)
        {
            message.Result = new IntPtr(message.Msg == EraseBackground ? 1 : HitTransparent);
            return;
        }
        if (message.Msg == 0x0F && still != null)
        {
            PaintData paint;
            IntPtr dc = BeginPaint(Handle, out paint);
            try { if (dc != IntPtr.Zero) PaintFrame(dc, still); }
            finally { EndPaint(Handle, ref paint); }
            return;
        }
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        still = null;
        if (Handle != IntPtr.Zero) DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XResolution, YResolution, Colors, Important;
    }

    // PAINTSTRUCT 在 x64 上占 72 字节，内容仅传给 EndPaint。
    [StructLayout(LayoutKind.Sequential, Size = 72)]
    private struct PaintData { }
    [DllImport("user32")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintData paint);
    [DllImport("user32")] private static extern bool EndPaint(IntPtr hwnd, ref PaintData paint);
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string text);
    [DllImport("user32")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr hwnd, int direction);
    [DllImport("user32")] private static extern IntPtr GetParent(IntPtr hwnd);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool ScreenToClient(IntPtr hwnd, ref Point point);
    [DllImport("user32")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, int key, byte alpha, int flags);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32")] private static extern int StretchDIBits(IntPtr dc, int x, int y, int w, int h, int sx, int sy, int sw, int sh, byte[] data, ref BitmapInfo info, int usage, int operation);
}

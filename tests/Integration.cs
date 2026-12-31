using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Integration
{
    [DllImport("user32")] private static extern IntPtr GetShellWindow();
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int process);
    [DllImport("user32")] private static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string caption);
    [DllImport("user32")] private static extern IntPtr GetWindow(IntPtr h, int cmd);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr h, out Rect rect);
    [DllImport("user32")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("user32")] private static extern bool InvalidateRect(IntPtr h, IntPtr rect, bool erase);
    private struct Rect { public int Left, Top, Right, Bottom; }

    private static IntPtr Layer()
    {
        return FindWindowEx(GetShellWindow(), IntPtr.Zero, null, "Skydive.DesktopVideo.Layer");
    }

    private static int DecoderCount()
    {
        string where = "ParentProcessId=" + Process.GetCurrentProcess().Id + " AND Name='ffmpeg.exe'";
        using (var query = new ManagementObjectSearcher("SELECT ProcessId FROM Win32_Process WHERE " + where))
        using (var results = query.Get()) return results.Count;
    }

    private static uint Pixel()
    {
        var h = Layer();
        Require(h != IntPtr.Zero, "no layer");
        var dc = GetDC(h);
        try { return GetPixel(dc, 64, 64); }
        finally { ReleaseDC(h, dc); }
    }

    private static IEnumerable<Control> Children(Control container)
    {
        foreach (Control child in container.Controls)
        {
            yield return child;
            foreach (Control c in Children(child)) yield return c;
        }
    }

    private static void Click(Control container, string title)
    {
        Children(container).OfType<Button>().Single(b => b.Text == title).PerformClick();
    }

    internal static void Require(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
    }

    private static async Task Until(Func<bool> condition, string description)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed.TotalSeconds > 12) throw new TimeoutException(description);
            await Task.Delay(40);
        }
    }

    private static readonly string Channel = @"Local\Yinglan.Tests." + Guid.NewGuid().ToString("N");

    private static void LoseTestLayer(IntPtr h)
    {
        int owner;
        GetWindowThreadProcessId(h, out owner);
        Require(h != IntPtr.Zero && owner == Process.GetCurrentProcess().Id && h == Layer(), "unexpected layer");
        Require(DestroyWindow(h), "remove test layer");
    }

    private static async Task VerifyBackground(Controller panel, IntPtr h)
    {
        ((Button)panel.Controls["close"]).PerformClick();
        await Until(() => !panel.Visible, "close to tray");
        Require(!panel.IsDisposed && Layer() == h && DecoderCount() == 1, "close lost playback");
        uint before = Pixel();
        await Until(() => Pixel() != before, "hidden player not advancing");
        using (var request = new InstanceChannel(Channel)) Require(!request.Primary, "duplicate controller");
        await Until(() => panel.Visible, "second launch did not bring back the library");
        Require(DecoderCount() == 1 && Layer() == h, "reopen restarted player");
        panel.Close();
        Require(!panel.Visible, "return to tray");
        LoseTestLayer(h);
        await Until(() => Layer() != IntPtr.Zero && Layer() != h, "hidden layer did not reconnect");
        await Until(() => Pixel() != 0 && Pixel() != uint.MaxValue, "no video after reconnect");
        Require(!panel.Visible && DecoderCount() == 1, "reconnect duplicated player");
        panel.TrayMenu.Items["open"].PerformClick();
        Require(panel.Visible && Layer() != IntPtr.Zero, "tray open");
        Console.WriteLine("PASS close to tray, hidden motion, single instance, layer recovery, reopen");
    }

    private static async Task Verify(Controller panel)
    {
        var icons = FindWindowEx(GetShellWindow(), IntPtr.Zero, "SHELLDLL_DefView", null);
        var background = GetWindow(icons, 2);
        var bounds = Screen.PrimaryScreen.Bounds;
        var store = new Library(Environment.CurrentDirectory);
        await panel.ImportFiles(new[] { "蓝色 样本.png", "demo.mp4", "蓝色 样本.png" });
        var list = Children(panel).OfType<ListBox>().Single();
        var video = list.Items.Cast<Wallpaper>().Single(w => !w.IsImage);
        var image = list.Items.Cast<Wallpaper>().Single(w => w.IsImage);
        var picture = Children(panel).OfType<PictureBox>().Single();
        Require(list.SelectedItem == image && picture.Image == image.Cover && Layer() == IntPtr.Zero, "import changed desktop");
        Require(panel.Text == "映岚" && Application.ProductName == panel.Text, "application name");
        Require(panel.Icon != null && panel.Icon.Width >= 16, "application icon");
        Require(panel.FormBorderStyle == FormBorderStyle.None, "system title bar visible");
        var original = panel.ClientSize;
        Button maximize = (Button)panel.Controls["maximize"];
        maximize.PerformClick();
        await Until(() => panel.WindowState == FormWindowState.Maximized && maximize.AccessibleName == "还原", "maximize");
        Require(Screen.FromControl(panel).WorkingArea.Contains(panel.Bounds), "maximized over taskbar");
        maximize.PerformClick();
        await Until(() => panel.WindowState == FormWindowState.Normal && panel.ClientSize == original, "restore");
        ((Button)panel.Controls["minimize"]).PerformClick();
        await Until(() => panel.WindowState == FormWindowState.Minimized, "minimize");
        panel.WindowState = FormWindowState.Normal;
        await Until(() => panel.ClientSize == original, "restore from minimized");
        panel.ClientSize = panel.MinimumSize;
        Require(picture.Parent.Top > list.Parent.Bottom && picture.Height > 0, "narrow view");
        panel.ClientSize = original;
        Require(picture.Parent.Left > list.Parent.Right && picture.Height > 0, "wide view");
        list.SelectedItem = video;
        Click(panel, "预览 3 秒");
        await Until(() => picture.Image != video.Cover, "preview first frame");
        Require(DecoderCount() == 1 && Layer() == IntPtr.Zero, "preview disturbed desktop");
        await Until(() => picture.Image == video.Cover, "preview timeout");
        Require(DecoderCount() == 0 && Layer() == IntPtr.Zero, "preview cleanup");
        list.SelectedItem = image;
        Require(Children(panel).OfType<Button>().Any(c => c.Text == "设为系统壁纸" && c.Enabled),
            "missing default image action");
        await WallpaperChecks.PrepareOnly(image);
        Click(panel, "临时显示");
        await Until(() => Children(panel).Any(c => c.Text == "临时显示中"), "temporary picture");
        Require(store.Entries().Count() == 2 && store.Entries().First()[3] == "1920", "mixed library or duplicates");
        var h = Layer();
        Rect rect;
        Require(GetWindowRect(h, out rect) && Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom) == bounds,
            "wallpaper escaped primary bounds");
        Require(GetWindow(h,3) == icons && GetWindow(h,2) == background, "desktop z order");
        uint still = Pixel();
        Require((still >> 16) > 100 && (still & 255) < 50, "picture pixel");
        InvalidateRect(h, IntPtr.Zero, true);
        await Task.Delay(600);
        Require(Pixel() == still && DecoderCount() == 0, "static repaint or decoder cleanup");
        list.SelectedItem = video;
        Click(panel, "预览 3 秒");
        await Until(() => picture.Image != video.Cover, "preview over still");
        list.SelectedItem = image;
        Require(DecoderCount() == 0 && Pixel() == still && picture.Image == image.Cover, "browse interrupt");
        list.SelectedItem = video;
        Click(panel, "应用到主屏");
        Click(panel, "取消应用");
        Require(DecoderCount() == 0 && Pixel() == still && Layer() == h, "cancel changed desktop");
        File.Move("demo.mp4", "moved.mp4");
        await Until(() => Children(panel).Any(c => c.Text == "重新导入"), "missing file recovery");
        Require(Pixel() == still && Layer() == h, "missing file changed desktop");
        File.Move("moved.mp4", "demo.mp4");
        await Until(() => Children(panel).Any(c => c.Text == "应用到主屏"), "restore file");
        Click(panel, "应用到主屏");
        await Until(() => Children(panel).Any(c => c.Text == "已应用"), "switch to video");
        Require(Layer() == h && DecoderCount() == 1, "duplicate window or decoder");
        await VerifyBackground(panel, h);
        uint last = Pixel();
        int transitions = 0;
        for (int i = 0; i < 45; i++)
        {
            await Task.Delay(110);
            uint color = Pixel();
            if (last != color) transitions++;
            last = color;
        }
        Require(transitions >= 4, "video did not loop");
        await panel.ImportFiles(new[] { "missing.mp4", "invalid.jpg" });
        Require(store.Entries().Count() == 2 && DecoderCount() == 1, "failed import disturbed playback");
        list.SelectedItem = image;
        Click(panel, "临时显示");
        await Until(() => Pixel() == still, "return to image");
        Require(DecoderCount() == 0, "video process remained");
        Click(panel, "停止并恢复");
        Require(Layer() == IntPtr.Zero && GetWindow(icons,2) == background, "restore");
        list.SelectedItem = video;
        Children(panel).OfType<Button>().Single(b => b.ContextMenuStrip != null).ContextMenuStrip.Items["remove"].PerformClick();
        Require(store.Entries().Count() == 1 && File.Exists("demo.mp4"), "non-destructive removal");
        await panel.ImportFiles(new[] { "demo.mp4" });
        Require(Layer() == IntPtr.Zero, "re-import changed desktop");
        Click(panel, "应用到主屏");
        await Until(() => Layer() != IntPtr.Zero, "restart");
        Console.WriteLine("PASS mixed import, switching, looping, repaint, error recovery, stop and restart");
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--online") || args.Contains("--hao-preview"))
        {
            try { (args.Contains("--hao-preview") ? HaoPreviewChecks.Run() : NetworkChecks.Run()).GetAwaiter().GetResult(); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Require(Layer() == IntPtr.Zero, "Stop wallpaper playback before running desktop tests.");
        using (var channel = new InstanceChannel(Channel))
        using (var panel = new Controller(null, channel))
        {
            panel.Shown += async delegate {
                try
                {
                    await Verify(panel);
                    panel.Close();
                    LoseTestLayer(Layer());
                    await Task.Delay(600);
                    panel.TrayMenu.Items["stop"].PerformClick();
                    await Task.Delay(1500);
                    Require(!panel.Visible && Layer() == IntPtr.Zero && DecoderCount() == 0, "tray stop");
                    panel.TrayMenu.Items["open"].PerformClick();
                    Console.WriteLine("PASS stop during recovery");
                    await InboxChecks.Run();
                    await panel.ImportFiles(new[] { "demo.mp4" });
                    Click(panel, "应用到主屏");
                    await Until(() => Layer() != IntPtr.Zero, "play before exit");
                    panel.Close();
                    Require(!panel.Visible && Layer() != IntPtr.Zero, "close before explicit exit");
                }
                catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
                finally { if (!panel.IsDisposed) panel.TrayMenu.Items["quit"].PerformClick(); }
            };
            Application.Run(panel);
        }
        Require(Layer() == IntPtr.Zero && DecoderCount() == 0, "close cleanup");
        Console.WriteLine("PASS close cleanup");
    }
}

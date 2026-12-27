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

    private static async Task Verify(Controller panel)
    {
        var icons = FindWindowEx(GetShellWindow(), IntPtr.Zero, "SHELLDLL_DefView", null);
        var background = GetWindow(icons, 2);
        var bounds = Screen.PrimaryScreen.Bounds;
        var store = new Library(Environment.CurrentDirectory);
        await panel.ImportFiles(new[] { "蓝色 样本.png", "demo.mp4", "蓝色 样本.png" });
        await Until(() => Children(panel).Any(c => c.Text == "显示中"), "apply picture");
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
        Click(Children(panel).Single(c => c.Text == "demo").Parent, "应用壁纸");
        await Until(() => Children(panel).Any(c => c.Text == "播放中"), "switch to video");
        Require(Layer() == h && DecoderCount() == 1, "duplicate window or decoder");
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
        Click(Children(panel).Single(c => c.Text == "蓝色 样本").Parent, "应用壁纸");
        await Until(() => Pixel() == still, "return to image");
        Require(DecoderCount() == 0, "video process remained");
        Click(panel, "停止并恢复");
        Require(Layer() == IntPtr.Zero && GetWindow(icons,2) == background, "restore");
        Click(Children(panel).Single(c => c.Text == "demo").Parent, "移出壁纸库");
        Require(store.Entries().Count() == 1 && File.Exists("demo.mp4"), "non-destructive removal");
        await panel.ImportFiles(new[] { "demo.mp4" });
        await Until(() => Layer() != IntPtr.Zero, "restart");
        Console.WriteLine("PASS mixed import, switching, looping, repaint, error recovery, stop and restart");
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--online"))
        {
            try { NetworkChecks.Run().GetAwaiter().GetResult(); }
            catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Require(Layer() == IntPtr.Zero, "Stop wallpaper playback before running desktop tests.");
        using (var panel = new Controller(null))
        {
            panel.Shown += async delegate {
                try
                {
                    await Verify(panel);
                    panel.StopPlayback();
                    await InboxChecks.Run();
                    await panel.ImportFiles(new[] { "demo.mp4" });
                    await Until(() => Layer() != IntPtr.Zero, "play before exit");
                }
                catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
                finally { panel.Close(); }
            };
            Application.Run(panel);
        }
        Require(Layer() == IntPtr.Zero && DecoderCount() == 0, "close cleanup");
        Console.WriteLine("PASS close cleanup");
    }
}

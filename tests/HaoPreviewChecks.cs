using System;
using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class HaoPreviewChecks
{
    private static async Task CheckSource()
    {
        var cancel = CancellationToken.None;
        var page = await Discovery.Search(Feed.HaoVideo, HaoVideos.Topic, 1, cancel);
        Integration.Require(page.Items.Count > 0, "No video cards on current public page");
        var entry = page.Items.First();
        Console.WriteLine("HaoWallpaper: {0} cards, first {1}", page.Items.Count, entry.Source);
        Integration.Require(entry.Video && entry.Asset == "" && Discovery.PageName(entry.Source) == "哲风壁纸",
            "Preview was exposed as an original");
        try { await Discovery.Resolve(entry, cancel); throw new Exception("Unverified download permitted"); }
        catch (InvalidOperationException) { }
        using (var poster = await CatalogWeb.Preview(entry, cancel))
            Integration.Require(poster.Width > 0, "blank thumbnail");

        string temp;
        using (var video = await HaoVideos.Open(entry.Source, cancel))
        {
            temp = video.FileName;
            Integration.Require(File.Exists(temp) && video.Duration > 0 && video.Resolution.Width > 0, "invalid preview");
            Console.WriteLine("Preview {0} {1} {2}s", video.Title, video.Resolution, video.Duration);
        }
        Integration.Require(!File.Exists(temp), "preview not disposed");
        Integration.Require(!HaoVideos.PublicAddress(new Uri("https://img.haowallpaper.com/full/original.mp4")) &&
            !HaoVideos.PublicAddress(new Uri("https://example.org/pre_cache_file/other.mp4")), "source restriction");
        Console.WriteLine("PASS HaoWallpaper public preview, poster, original isolation and cleanup");
    }

    private static async Task Until(Func<bool> check, string description)
    {
        var time = Stopwatch.StartNew();
        while (!check())
        {
            if (time.Elapsed.TotalSeconds > 40) throw new TimeoutException(description);
            await Task.Delay(120);
        }
    }

    private static int Fingerprint(Bitmap frame)
    {
        int hash = 0;
        for (int i = 20; i < frame.Width; i += 55)
            for (int j = 20; j < frame.Height; j += 45)
                hash = unchecked(hash * 31 + frame.GetPixel(i, j).ToArgb());
        return hash;
    }

    private static async Task CheckWindow(Controller window)
    {
        var desktop = Integration.Layer();
        var files = Directory.GetFiles(Path.GetTempPath(), "YinglanView-*.mp4");
        Integration.Click(window, "哲风视频");
        var gallery = window.OwnedForms.OfType<Gallery>().Single();
        var all = new Func<Control[]>(() => Integration.Children(gallery).ToArray());
        var screen = all().OfType<ArtBox>().Single(p => p.AccessibleName == "哲风视频画面");
        Func<bool> playing = () => screen.Visible && screen.Image != null;
        await Until(() => all().OfType<ArtBox>().Count(p => p.PlayBadge && p.Image != null) >= 2, "gallery covers");
        var choices = all().OfType<Button>().Where(b => (b.AccessibleName ?? "").StartsWith("预览 ")).ToArray();
        Integration.Require(choices.Length > 1, "no video selection");
        Console.WriteLine("Video cards: " + choices.Length);
        choices.First().PerformClick();
        await Until(playing, "video cannot start");
        var first = (Bitmap)screen.Image;
        int start = Fingerprint(first);
        await Until(() => Fingerprint(first) != start, "preview static");
        await Task.Delay(5500);
        int later = Fingerprint(first);
        await Until(() => Fingerprint(first) != later, "playback did not continue");
        Integration.Require(Integration.Layer() == desktop, "preview disturbed desktop");
        Integration.Click(gallery, "下一条");
        await Until(() => playing() && !ReferenceEquals(first, screen.Image), "switch failed");
        Integration.Click(gallery, "停止预览");
        await Until(() => Integration.DecoderCount() == 0, "preview decoder still running");
        Integration.Click(gallery, "重新播放");
        await Until(playing, "replay failed");
        Integration.Click(gallery, "上一条");
        Integration.Click(gallery, "返回列表");
        Integration.Click(gallery, "哲风壁纸接收");
        var field = all().OfType<TextBox>().Single(t => !t.ReadOnly);
        field.Text = "https://haowallpaper.com/homeViewLook/18249921433095552";
        Integration.Click(gallery, "视频预览");
        await Until(playing, "link preview failed");
        Integration.Click(gallery, "返回接收");
        Integration.Require(field.Text.EndsWith("18249921433095552"), "lost source address");
        gallery.Close();
        await Until(() => !Directory.GetFiles(Path.GetTempPath(), "YinglanView-*.mp4").Except(files).Any(), "stale clip");
        Integration.Require(!File.Exists("library.tsv") && !Directory.Exists("media") &&
            Integration.Layer() == desktop && Integration.DecoderCount() == 0, "preview imported or disturbed desktop");
        Console.WriteLine("PASS motion, loop, navigation, cancel, replay, URL, no imports, desktop unchanged");
    }

    internal static void Run()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var channel = new InstanceChannel(@"Local\Yinglan.PreviewTests." + Guid.NewGuid().ToString("N")))
        using (var window = new Controller(null, channel))
        {
            window.Shown += async delegate {
                try { await CheckSource(); await CheckWindow(window); }
                catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
                finally { window.Quit(); }
            };
            Application.Run(window);
        }
    }
}

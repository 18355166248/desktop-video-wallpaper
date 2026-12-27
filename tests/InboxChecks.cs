using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class InboxChecks
{
    internal static async Task Run()
    {
        var folder = Directory.CreateDirectory("Inbox").FullName;
        string original = Path.Combine(folder, HaoInbox.Prefix + "已有图片.png");
        File.Copy("蓝色 样本.png", original);
        var inbox = new HaoInbox(folder);
        string image = Path.Combine(folder, HaoInbox.Prefix + "新图片.png");
        File.Copy(original, image);
        File.Copy(original, Path.Combine(folder, "其他文件.png"));
        File.WriteAllText(image + ".crswap", "");
        Integration.Require(inbox.TakeReady() == null && inbox.TakeReady() == null, "noticed old/unrelated/partial downloads");
        File.Delete(image + ".crswap");
        using (var locked = File.Open(image, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Integration.Require(inbox.TakeReady() == null && inbox.TakeReady() == null, "imported locked file");
        }
        Integration.Require(inbox.TakeReady() == image && inbox.TakeReady() == null, "new picture or repeated notification");
        string clip = Path.Combine(folder, HaoInbox.Prefix + "视频_1920x1080.mp4");
        File.Copy("demo.mp4", clip);
        Integration.Require(inbox.TakeReady() == null && inbox.TakeReady() == clip, "new video not received");
        var library = new Library(Directory.CreateDirectory("managed").FullName);
        var storage = new Acquisition(library.Folder);
        const string page = "https://haowallpaper.com/homeViewLook/17429992885046656";
        Integration.Require(HaoInbox.Page(page + "?tracking=1") == page, "source cleanup");
        bool rejected = false;
        try { HaoInbox.Page("https://example.org/homeViewLook/1"); }
        catch (InvalidDataException) { rejected = true; }
        Integration.Require(rejected, "unexpected source URL");
        var progress = new Progress<string>();
        Directory.CreateDirectory(library.Folder);
        string namedCopy = Path.Combine(library.Folder, "已改名的旧素材.png");
        File.Copy(original, namedCopy);
        var picture = await storage.Receive(image, "图片", page, true, progress, CancellationToken.None);
        var repeated = await storage.Receive(original, "重复", page, true, progress, CancellationToken.None);
        var movie = await storage.Receive(clip, "视频 · 网站导出版", page, true, progress, CancellationToken.None);
        Integration.Require(picture.Path == namedCopy && picture.Path == repeated.Path && File.Exists(image) && File.Exists(clip), "deduplication or original lost");
        library.Save(new[] { picture, movie });
        var rows = library.Entries().ToArray();
        Integration.Require(rows.Length == 2 && rows[1][1].Contains("网站导出版") &&
            rows.All(row => row[2] == page && row[3] == "1920" && File.Exists(row[0])), "source/metadata persistence");
        picture.Cover.Dispose();
        repeated.Cover.Dispose();
        movie.Cover.Dispose();

        var abort = new CancellationTokenSource();
        abort.Cancel();
        try { await storage.Receive(image, "取消", page, true, progress, abort.Token); throw new Exception("ignored cancellation"); }
        catch (OperationCanceledException) { }
        finally { abort.Dispose(); }
        try { await storage.Receive("invalid.jpg", "损坏", page, true, progress, CancellationToken.None);
              throw new Exception("accepted corrupt file"); }
        catch (InvalidDataException) { }
        try { await storage.Receive("small.png", "低分辨率", page, true, progress, CancellationToken.None);
              throw new Exception("HD check failed"); }
        catch (InvalidDataException error) { Integration.Require(error.Message.Contains("320 × 180"), "HD error"); }
        Integration.Require(Directory.GetFiles(library.Folder).Length == 2, "file cleanup");
        Console.WriteLine("PASS inbox, stable files, duplicate, source link, HD filter, cancellation and recovery");
    }
}

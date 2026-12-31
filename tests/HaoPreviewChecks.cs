using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class HaoPreviewChecks
{
    internal static async Task Run()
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
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal static class NetworkChecks
{
    private static async Task<Wallpaper> Import(Feed feed, string query, bool hd, Acquisition storage)
    {
        var clock = Stopwatch.StartNew();
        var results = await Discovery.Search(feed, query, 1, CancellationToken.None);
        Integration.Require(results.Items.Count > 0, feed + " returned no results");
        Candidate first = results.Items.First();
        using (var thumb = await CatalogWeb.Preview(first, CancellationToken.None))
            Integration.Require(thumb.Width > 0, "thumbnail");
        var media = await storage.Fetch(first, hd, new Progress<string>(), CancellationToken.None);
        Integration.Require(media.IsImage == !first.Video && File.Exists(media.Path), "saved media");
        Console.WriteLine("PASS {0} {1} {2} {3} bytes ({4:0.0}s)", feed, media.Source, media.Resolution,
            new FileInfo(media.Path).Length, clock.Elapsed.TotalSeconds);
        return media;
    }

    internal static async Task Run()
    {
        var store = new Library(Environment.CurrentDirectory);
        var storage = new Acquisition(store.Folder);
        var pic = await Import(Feed.Wallhaven, "风景", true, storage);
        var clip = await Import(Feed.NasaVideo, "地球延时", false, storage);
        store.Save(new[] { pic, clip });
        Integration.Require(store.Entries().All(e => File.Exists(e[0]) && Discovery.PageName(e[2]) != ""), "saved catalog");
        Integration.Require(!Directory.EnumerateFiles(store.Folder).Any(p => p.Contains(".part")), "partial transfer");
        pic.Cover.Dispose();
        clip.Cover.Dispose();
    }
}

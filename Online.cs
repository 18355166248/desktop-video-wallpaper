using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal enum Feed { Wallhaven, NasaVideo, NasaImage, HaoVideo }

internal sealed class Candidate
{
    public readonly string Title, Source, Thumbnail, Asset;
    public readonly bool Video;
    public readonly Size Dimensions;
    public readonly long Bytes;

    public Candidate(string title, string source, string thumbnail, string asset, bool video, Size dimensions, long bytes)
    {
        Title = Regex.Replace(WebUtility.HtmlDecode(title), @"\s+", " ").Trim();
        Source = source;
        Thumbnail = thumbnail;
        Asset = asset;
        Video = video;
        Dimensions = dimensions;
        Bytes = bytes;
    }
}

internal sealed class Results
{
    public readonly List<Candidate> Items = new List<Candidate>();
    public readonly bool HasNext;
    public Results(bool hasNext) { HasNext = hasNext; }
}

internal static class CatalogWeb
{
    private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
        UseCookies = false, AllowAutoRedirect = false, SslProtocols = SslProtocols.Tls12,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
    }) { Timeout = TimeSpan.FromSeconds(30) };

    private static readonly string[] Hosts = {
        "wallhaven.cc", "w.wallhaven.cc", "th.wallhaven.cc",
        "images-api.nasa.gov", "images-assets.nasa.gov"
    };

    private static Uri Resource(string value)
    {
        Uri uri;
        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || !uri.IsDefaultPort ||
            (!Hosts.Contains(uri.Host) && !HaoVideos.PublicAddress(uri)) || uri.UserInfo != "" ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.Host == "images-assets.nasa.gov")))
            throw new InvalidDataException("素材地址不属于支持的来源。");
        // NASA 的公开清单中部分地址仍标记为 HTTP。
        return new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri;
    }

    public static async Task Transfer(string url, Stream output, long limit, long expected, TimeSpan timeout,
        Action<long,long> progress, CancellationToken cancel)
    {
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        using (var request = new HttpRequestMessage(HttpMethod.Get, Resource(url)))
        {
            deadline.CancelAfter(timeout);
            var token = deadline.Token;
            request.Headers.UserAgent.ParseAdd("DesktopVideoWallpaper/1.0");
            try
            {
                using (var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                using (token.Register(response.Dispose))
                {
                    int status = (int)response.StatusCode;
                    if (status == 429) throw new IOException("网站请求次数已达上限，请稍后重试。");
                    if (status != 200) throw new IOException("网站返回 HTTP " + status + "，请稍后重试。");
                    long total = response.Content.Headers.ContentLength ?? 0;
                    if (total > limit) throw new InvalidDataException("文件超过限制（" + limit / 1048576 + " MiB）。");
                    using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        byte[] buffer = new byte[81920];
                        long count = 0, reported = 0;
                        int n;
                        while ((n = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0)
                        {
                            count += n;
                            if (count > limit) throw new InvalidDataException("响应超过大小限制。");
                            await output.WriteAsync(buffer, 0, n, token).ConfigureAwait(false);
                            if (progress != null && count - reported >= 524288)
                            {
                                progress(count, total);
                                reported = count;
                            }
                        }
                        token.ThrowIfCancellationRequested();
                        if (count == 0 || (total > 0 && count != total) || (expected > 0 && count != expected))
                            throw new InvalidDataException("文件长度与来源不一致，已取消导入。");
                        if (progress != null) progress(count, total);
                    }
                }
            }
            catch (Exception error)
            {
                cancel.ThrowIfCancellationRequested();
                if (deadline.IsCancellationRequested || error is TaskCanceledException)
                    throw new TimeoutException("网站响应超时，请稍后重试。", error);
                throw;
            }
        }
    }

    public static async Task<T> Json<T>(string url, CancellationToken cancel)
    {
        using (var data = new MemoryStream())
        {
            await Transfer(url, data, 4194304, 0, TimeSpan.FromSeconds(28), null, cancel).ConfigureAwait(false);
            var parser = new JavaScriptSerializer { MaxJsonLength = 4194304, RecursionLimit = 32 };
            return parser.Deserialize<T>(Encoding.UTF8.GetString(data.ToArray()));
        }
    }

    public static async Task<Bitmap> Preview(Candidate option, CancellationToken cancel)
    {
        using (var stream = new MemoryStream())
        {
            await Transfer(option.Thumbnail, stream, 3145728, 0, TimeSpan.FromSeconds(18), null, cancel).ConfigureAwait(false);
            // 哲风的部分 PNG 地址实际返回 WebP，按文件头选择解码器。
            if (stream.Length >= 12 && Encoding.ASCII.GetString(stream.GetBuffer(), 8, 4) == "WEBP")
                return MediaTools.DecodeWebP(stream.ToArray(), cancel);
            stream.Position = 0;
            using (var image = Image.FromStream(stream, false, true))
            {
                var crop = new Bitmap(440, 248);
                using (var canvas = Graphics.FromImage(crop))
                {
                    float ratio = Math.Max(440f / image.Width, 248f / image.Height);
                    float w = image.Width * ratio, h = image.Height * ratio;
                    canvas.DrawImage(image, (440 - w) / 2, (248 - h) / 2, w, h);
                }
                return crop;
            }
        }
    }
}

internal static class Discovery
{
    private static readonly Dictionary<string,string> Keywords = new Dictionary<string,string> {
        {"风景","landscape"}, {"森林","forest"}, {"山脉","mountains"}, {"雪山","snow mountains"},
        {"海洋","ocean"}, {"海边","beach"}, {"夜景","city night"}, {"星空","stars"}, {"太空","space"},
        {"赛博朋克","cyberpunk"}, {"动漫","anime scenery"}, {"日落","sunset"}, {"宇宙","galaxy"},
        {"地球","earth"}, {"月球","moon"}, {"太阳","sun"}, {"极光","aurora"}, {"星云","nebula"},
        {"地球延时","earth timelapse"}, {"火星","mars"}, {"银河","milky way"}
    };

    public static async Task<Results> Search(Feed feed, string input, int page, CancellationToken cancel)
    {
        if (page < 1 || page > 10000) throw new ArgumentOutOfRangeException("page");
        string query = input.Trim();
        if (query.Length > 100) throw new ArgumentException("关键词不能超过 100 个字符。");
        if (feed == Feed.HaoVideo) return await HaoVideos.List(query, page, cancel).ConfigureAwait(false);
        if (Keywords.ContainsKey(query)) query = Keywords[query];
        string key = Uri.EscapeDataString(query);
        if (feed == Feed.Wallhaven)
        {
            string url = "https://wallhaven.cc/api/v1/search?q=" + key +
                "&categories=110&purity=100&ratios=landscape&atleast=1920x1080&sorting=toplist&topRange=1M&page=" + page;
            var result = await CatalogWeb.Json<WallPage>(url, cancel).ConfigureAwait(false);
            var hits = new Results(result.meta.last_page > page);
            foreach (var row in result.data)
            {
                if (row.purity != "sfw" || row.dimension_x < 1920 || row.dimension_y < 1080 ||
                    row.thumbs == null || !Regex.IsMatch(row.id, "^[A-Za-z0-9]+$")) continue;
                hits.Items.Add(new Candidate((query.Length == 0 ? "Wallhaven" : input.Trim()) + " · " + row.id,
                    "https://wallhaven.cc/w/" + row.id, row.thumbs.large, row.path, false,
                    new Size(row.dimension_x, row.dimension_y), row.file_size));
            }
            return hits;
        }
        if (key.Length == 0) key = "earth";
        bool video = feed == Feed.NasaVideo;
        string address = "https://images-api.nasa.gov/search?q=" + key + "&media_type=" +
            (video ? "video" : "image") + "&page_size=12&page=" + page;
        var collection = (await CatalogWeb.Json<NasaPage>(address, cancel).ConfigureAwait(false)).collection;
        var results = new Results(collection.metadata.total_hits > page * 12);
        foreach (var item in collection.items)
        {
            if (item.data == null || item.data.Length == 0 || item.links == null) continue;
            var record = item.data[0];
            var poster = item.links.Where(l => l.render == "image")
                .OrderBy(l => Math.Abs(400 - l.width)).FirstOrDefault();
            if (poster == null || String.IsNullOrWhiteSpace(record.nasa_id) || String.IsNullOrWhiteSpace(item.href)) continue;
            results.Items.Add(new Candidate(record.title ?? record.nasa_id,
                "https://images.nasa.gov/details/" + Uri.EscapeDataString(record.nasa_id),
                poster.href, item.href, video, Size.Empty, 0));
        }
        return results;
    }

    public static async Task<string> Resolve(Candidate item, CancellationToken cancel)
    {
        if (String.IsNullOrWhiteSpace(item.Asset)) throw new InvalidOperationException("预览不能直接入库，请在哲风官网下载原片。");
        if (!item.Asset.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return item.Asset;
        var assets = await CatalogWeb.Json<string[]>(item.Asset, cancel).ConfigureAwait(false);
        string[] order = item.Video ? new[] { "~orig.mp4", "~large.mp4", "~orig.mov" } :
            new[] { "~orig.jpg", "~orig.jpeg", "~orig.png", "~orig.tif", "~orig.tiff", "~large.jpg" };
        foreach (string suffix in order)
        {
            string url = assets.FirstOrDefault(s => s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (url != null) return url;
        }
        throw new InvalidDataException("网站没有提供可导入的完整媒体文件。");
    }

    public static string PageName(string link)
    {
        Uri uri;
        if (!Uri.TryCreate(link, UriKind.Absolute, out uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo != "") return "";
        switch (uri.Host)
        {
            case "wallhaven.cc": return "Wallhaven";
            case "images.nasa.gov": return "NASA";
            case "haowallpaper.com": return "哲风壁纸";
            default: return "";
        }
    }

    private class WallPage { public Wall[] data { get; set; } public WallMeta meta { get; set; } }
    private class WallMeta { public int last_page { get; set; } }
    private class Wall
    {
        public string id { get; set; }
        public string path { get; set; }
        public string purity { get; set; }
        public int dimension_x { get; set; }
        public int dimension_y { get; set; }
        public long file_size { get; set; }
        public Thumb thumbs { get; set; }
    }
    private class Thumb { public string large { get; set; } }
    private class NasaPage { public Collection collection { get; set; } }
    private class Collection { public Asset[] items { get; set; } public NasaMeta metadata { get; set; } }
    private class NasaMeta { public int total_hits { get; set; } }
    private class Asset
    {
        public string href { get; set; }
        public AssetData[] data { get; set; }
        public Link[] links { get; set; }
    }
    private class AssetData { public string title { get; set; } public string nasa_id { get; set; } }
    private class Link { public string href { get; set; } public string render { get; set; } public int width { get; set; } }
}

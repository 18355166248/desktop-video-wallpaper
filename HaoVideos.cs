using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

internal static class HaoVideos
{
    internal const string Topic = "动态电脑壁纸";
    private static readonly Regex Cards = new Regex(@"<div\s+class=""card""", RegexOptions.IgnoreCase);
    private static readonly Regex Details = new Regex(@"<a\b[^>]*\bhref=""(/homeViewLook/[a-z0-9_-]+)""", RegexOptions.IgnoreCase);
    private static readonly Regex Video = new Regex(@"<video\b[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex Poster = new Regex(@"<img\b[^>]*\bvideo-preview-poster\b[^>]*>", RegexOptions.IgnoreCase);

    internal static bool PublicAddress(Uri uri)
    {
        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo != "") return false;
        if (uri.Host == "haowallpaper.com")
            return uri.AbsolutePath == "/homeView" || Regex.IsMatch(uri.AbsolutePath, @"^/homeViewLook/[a-zA-Z0-9_-]+/?$");
        if (uri.Host != "img.haowallpaper.com") return false;
        return Regex.IsMatch(uri.AbsolutePath, @"^/cache_file/[\w/-]+\.(png|jpg|jpeg)$") || IsClip(uri);
    }

    private static bool IsClip(Uri uri)
    {
        return uri.Host == "img.haowallpaper.com" &&
            Regex.IsMatch(uri.AbsolutePath, @"^/(pre_cache_file|video_reduce_file)/[\w/-]+\.mp4$");
    }

    private static string Attribute(string tag, string field)
    {
        return WebUtility.HtmlDecode(Regex.Match(tag, @"\s" + field + @"\s*=\s*""([^""]+)""",
            RegexOptions.IgnoreCase).Groups[1].Value);
    }

    private static string Name(string tag)
    {
        return Attribute(tag, "title").Replace("「哲风壁纸」", "").Trim();
    }

    private static async Task<string> Page(string url, CancellationToken cancel)
    {
        using (var data = new MemoryStream())
        {
            await CatalogWeb.Transfer(url, data, 2 * 1048576, 0, TimeSpan.FromSeconds(18), null, cancel).ConfigureAwait(false);
            return Encoding.UTF8.GetString(data.ToArray());
        }
    }

    internal static async Task<Results> List(string keyword, int page, CancellationToken cancel)
    {
        string tag = String.IsNullOrWhiteSpace(keyword) ? Topic : keyword.Trim();
        string url = HaoInbox.Home + "?" + (page > 1 ? "page=" + page + "&" : "") + "lbName=" + Uri.EscapeDataString(tag);
        string html = await Page(url, cancel).ConfigureAwait(false);
        var result = new Results(Regex.IsMatch(html, @"href=""/homeView\?[^""]*\bpage=" + (page + 1) + @"(?:&|"")"));
        var found = new HashSet<string>(StringComparer.Ordinal);
        // 只读取用户当前浏览页里带视频和封面的卡片，点开后才请求该条预览。
        foreach (var card in Cards.Split(html))
        {
            cancel.ThrowIfCancellationRequested();
            string video = Video.Match(card).Value;
            if (video.Length == 0) continue;
            string path = Details.Match(card).Groups[1].Value;
            string cover = Attribute(Poster.Match(card).Value, "src");
            Uri uri;
            if (path == "" || !Uri.TryCreate(cover, UriKind.Absolute, out uri) ||
                !PublicAddress(uri) || uri.Host != "img.haowallpaper.com" || IsClip(uri) || !found.Add(path)) continue;
            string title = Name(video);
            result.Items.Add(new Candidate(title == "" ? "动态壁纸" : title,
                "https://haowallpaper.com" + path, cover, "", true, Size.Empty, 0));
            if (result.Items.Count == 24) break;
        }
        if (result.Items.Count == 0 && !html.Contains("pc-wallpaper-main"))
            throw new InvalidDataException("哲风页面暂不可用。可前往官网检查访问状态。");
        return result;
    }

    internal static async Task<HaoClip> Open(string page, CancellationToken cancel)
    {
        string source = HaoInbox.Page(page);
        if (source == HaoInbox.Home) throw new InvalidDataException("请选择动态壁纸或粘贴哲风详情页网址。");
        string html = await Page(source, cancel).ConfigureAwait(false);
        string tag = Video.Match(html).Value;
        string preview = Attribute(tag, "src");
        Uri uri;
        if (!Uri.TryCreate(preview, UriKind.Absolute, out uri) || !PublicAddress(uri) || !IsClip(uri))
            throw new InvalidDataException("此详情页没有提供可播放的视频预览，请检查是否为动态壁纸。");

        string file = Path.Combine(Path.GetTempPath(), "YinglanView-" + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await CatalogWeb.Transfer(preview, output, 24 * 1048576, 0, TimeSpan.FromSeconds(40), null, cancel)
                    .ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            var inspected = MediaTools.Inspect(file, Name(tag), source, cancel);
            inspected.Cover.Dispose();
            cancel.ThrowIfCancellationRequested();
            return new HaoClip(file, inspected.Name, inspected.Resolution, inspected.Duration);
        }
        catch
        {
            if (File.Exists(file)) File.Delete(file);
            throw;
        }
    }
}

internal sealed class HaoClip : IDisposable
{
    internal readonly string FileName, Title;
    internal readonly Size Resolution;
    internal readonly double Duration;

    internal HaoClip(string file, string title, Size size, double duration)
    {
        FileName = file;
        Title = title;
        Resolution = size;
        Duration = duration;
    }

    public void Dispose() { File.Delete(FileName); }
}

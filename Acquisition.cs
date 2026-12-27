using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

internal sealed class Acquisition
{
    private const long Limit = 536870912;
    private readonly string folder;

    public Acquisition(string destination) { folder = destination; }

    private static string Digest(string path)
    {
        using (var input = File.OpenRead(path))
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    private string Publish(string temporary, string suffix, CancellationToken cancel)
    {
        var input = new FileInfo(temporary);
        string hash = Digest(temporary);
        string destination = Path.Combine(folder, "wall-" + hash.Substring(0, 24) + suffix);
        // 旧版库使用可读文件名，先按长度筛选，再用完整摘要确认是否已有相同文件。
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            cancel.ThrowIfCancellationRequested();
            if (file.Name.StartsWith(".", StringComparison.Ordinal) ||
                !String.Equals(file.Extension, suffix, StringComparison.OrdinalIgnoreCase) ||
                (file.Attributes & FileAttributes.ReparsePoint) != 0 || file.Length != input.Length) continue;
            if (Digest(file.FullName) == hash) return file.FullName;
        }
        cancel.ThrowIfCancellationRequested();
        File.Move(temporary, destination);
        return destination;
    }

    public async Task<Wallpaper> Fetch(Candidate item, bool requireHd, IProgress<string> progress, CancellationToken cancel)
    {
        string address = await Discovery.Resolve(item, cancel).ConfigureAwait(false);
        string suffix = Path.GetExtension(new Uri(address).AbsolutePath).ToLowerInvariant();
        if (Discovery.PageName(item.Source) == "" || !MediaTools.Supported(suffix) || MediaTools.IsImage(suffix) == item.Video)
            throw new InvalidDataException("不支持此来源或文件格式。");
        if (item.Bytes > Limit) throw new InvalidDataException("此文件超过 512 MiB，已跳过。");
        return await Save(item.Title, item.Source, suffix, requireHd, progress, cancel,
            async stream => {
                await CatalogWeb.Transfer(address, stream, Limit, item.Bytes, TimeSpan.FromMinutes(8),
                    (done, total) => progress.Report("下载中  " + (done / 1048576.0).ToString("0.0") +
                        (total > 0 ? " / " + (total / 1048576.0).ToString("0.0") : "") + " MiB"), cancel)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    public Task<Wallpaper> Receive(string file, string title, string source, bool requireHd,
        IProgress<string> progress, CancellationToken cancel)
    {
        string path = MediaTools.LocalFile(file);
        return Save(title, source, Path.GetExtension(path).ToLowerInvariant(), requireHd, progress, cancel,
            async stream => {
                using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
                {
                    if (input.Length == 0) throw new InvalidDataException("文件尚未保存完成。");
                    await input.CopyToAsync(stream, 81920, cancel).ConfigureAwait(false);
                }
            });
    }

    private async Task<Wallpaper> Save(string title, string source, string suffix, bool requireHd,
        IProgress<string> progress, CancellationToken cancel, Func<FileStream,Task> fill)
    {
        cancel.ThrowIfCancellationRequested();
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".part" + suffix);
        Wallpaper inspected = null;
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await fill(file).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
            progress.Report("正在检查尺寸和完整性…");
            inspected = MediaTools.Inspect(temporary, title, source, cancel);
            if (requireHd && (inspected.Resolution.Width < 1920 || inspected.Resolution.Height < 1080))
                throw new InvalidDataException(String.Format("实际 {0} × {1}，未达到 1920 × 1080。",
                    inspected.Resolution.Width, inspected.Resolution.Height));
            MediaTools.Verify(temporary, cancel);
            string destination = Publish(temporary, suffix, cancel);
            return new Wallpaper(destination, title, source, inspected.Resolution, inspected.Duration, inspected.Cover);
        }
        catch
        {
            if (inspected != null) inspected.Cover.Dispose();
            throw;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

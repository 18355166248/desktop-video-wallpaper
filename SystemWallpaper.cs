using System;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

internal sealed class WallpaperRecord
{
    public string Title { get; set; }
    public string Source { get; set; }
    public DesktopState Previous { get; set; }
}

internal sealed class SystemWallpaper
{
    private readonly string folder;
    private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();

    internal SystemWallpaper(string directory) { folder = Path.GetFullPath(directory); }
    internal bool HasStorage { get { return Directory.Exists(folder); } }

    internal WallpaperRecord Read(string monitor, string image)
    {
        if (String.IsNullOrEmpty(image) ||
            !String.Equals(Path.GetDirectoryName(image), folder, StringComparison.OrdinalIgnoreCase)) return null;
        string path = Path.ChangeExtension(image, ".json");
        if (!File.Exists(path)) return null;
        var data = serializer.Deserialize<WallpaperRecord>(File.ReadAllText(path, Encoding.UTF8));
        if (data == null || data.Previous == null || data.Previous.Monitor != monitor ||
            String.IsNullOrEmpty(data.Source) || String.IsNullOrEmpty(data.Title)) return null;
        return data;
    }

    internal string Prepare(Wallpaper item, Size size, DesktopState before, CancellationToken cancel)
    {
        var image = MediaTools.DesktopImage(item.Path, size, cancel);
        cancel.ThrowIfCancellationRequested();
        var record = new WallpaperRecord {
            Source = item.Path, Title = item.Name,
            Previous = before
        };
        var metadata = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(record));
        string id;
        using (var hash = SHA256.Create())
        {
            hash.TransformBlock(metadata, 0, metadata.Length, metadata, 0);
            hash.TransformFinalBlock(image, 0, image.Length);
            id = BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
        }
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, id + ".png");
        // 恢复记录先落盘，Windows 引用的图片不会被后续切换原地覆盖。
        SaveOnce(Path.ChangeExtension(path, ".json"), metadata);
        SaveOnce(path, image);
        return path;
    }

    private static void SaveOnce(string path, byte[] contents)
    {
        if (File.Exists(path)) return;
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, contents);
            File.Move(temp, path);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

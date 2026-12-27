using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

internal sealed class HaoInbox
{
    public const string Home = "https://haowallpaper.com/homeView";
    public const string Prefix = "【哲风壁纸】";
    private readonly string folder;
    private readonly Dictionary<string,string> processed = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> pending = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string Downloads()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr ptr;
        int result = SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out ptr);
        try
        {
            if (result == 0) return Marshal.PtrToStringUni(ptr);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }

    public static string Page(string input)
    {
        string value = input.Trim();
        if (value == "") return Home;
        Uri uri;
        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) || Discovery.PageName(value) != "哲风壁纸" ||
            !Regex.IsMatch(uri.AbsolutePath, @"^/homeViewLook/[A-Za-z0-9_-]+/?$"))
            throw new InvalidDataException("请粘贴哲风壁纸详情页网址，或留空前往网站。");
        return uri.GetLeftPart(UriPartial.Path);
    }

    public HaoInbox(string directory)
    {
        folder = Path.GetFullPath(directory);
        if (folder.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(folder)).DriveType == DriveType.Network || !Directory.Exists(folder))
            throw new DirectoryNotFoundException("请选择存在的本地下载文件夹。");
        foreach (var file in Files()) processed[file.FullName] = Stamp(file);
    }

    private IEnumerable<FileInfo> Files()
    {
        return new DirectoryInfo(folder).EnumerateFiles(Prefix + "*", SearchOption.TopDirectoryOnly)
            .Where(f => MediaTools.Supported(f.Name) && (f.Attributes & FileAttributes.ReparsePoint) == 0);
    }

    private static string Stamp(FileInfo file)
    {
        return file.Length + "/" + file.LastWriteTimeUtc.Ticks;
    }

    // 重命名和浏览器落盘可能分开完成。等两次轮询一致，并确认没有写入句柄。
    public string TakeReady()
    {
        foreach (FileInfo file in Files().OrderBy(f => f.LastWriteTimeUtc))
        {
            string name = file.FullName;
            string stamp = Stamp(file);
            string previous;
            if (file.Length <= 0 || (processed.TryGetValue(name, out previous) && previous == stamp)) continue;
            if (File.Exists(name + ".crswap") || File.Exists(name + ".crdownload") || File.Exists(name + ".part"))
                continue;
            if (!pending.TryGetValue(name, out previous) || previous != stamp)
            {
                pending[name] = stamp;
                continue;
            }
            try
            {
                using (var input = File.Open(name, FileMode.Open, FileAccess.Read, FileShare.None))
                    if (input.Length != file.Length) continue;
            }
            catch (IOException) { continue; }
            processed[name] = stamp;
            pending.Remove(name);
            return name;
        }
        return null;
    }
}

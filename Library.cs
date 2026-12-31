using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal sealed class Wallpaper
{
    public readonly string Path, Name, Source;
    public readonly Size Resolution;
    public readonly double Duration;
    public readonly Bitmap Cover;
    public bool IsImage { get { return MediaTools.IsImage(Path); } }
    public override string ToString() { return Name; }

    public Wallpaper(string path, string name, string source, Size resolution, double duration, Bitmap cover)
    {
        Path = path;
        Name = name;
        Source = source;
        Resolution = resolution;
        Duration = duration;
        Cover = cover;
    }
}

internal static class MediaTools
{
    public const string Pictures = "*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.tif;*.tiff;*.avif;*.gif";
    public const string Videos = "*.mp4;*.mkv;*.mov;*.webm;*.avi;*.m4v;*.wmv;*.ts;*.ogv";
    private static readonly HashSet<string> Images = Extensions(Pictures);
    private static readonly HashSet<string> Movies = Extensions(Videos);

    private static HashSet<string> Extensions(string formats)
    {
        return new HashSet<string>(formats.Split(';').Select(x => x.Substring(1)), StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsImage(string path) { return Images.Contains(Path.GetExtension(path)); }
    public static bool Supported(string path) { return IsImage(path) || Movies.Contains(Path.GetExtension(path)); }

    public static string Find(string exe)
    {
        string links = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Microsoft\WinGet\Links", exe);
        if (File.Exists(links)) return links;
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string folder = entry.Trim().Trim('"');
            if (folder.Length < 3 || folder[1] != ':' || folder[2] != '\\') continue;
            string path = Path.Combine(folder, exe);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("找不到本机 " + exe);
    }

    public static string LocalFile(string file)
    {
        string path = Path.GetFullPath(file);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network || !File.Exists(path))
            throw new FileNotFoundException("本地文件不存在或已移走。");
        if (!Supported(path)) throw new InvalidDataException("不支持此文件类型，请选择图片或视频。");
        return path;
    }

    private static byte[] ReadOutput(string exe, string arguments, int timeout, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo {
            FileName = Find(exe), Arguments = "-v error -protocol_whitelist file " +
                "-format_whitelist " + Formats + " " + arguments,
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        using (var process = Process.Start(info))
        using (var buffer = new MemoryStream())
        {
            try
            {
                Task copy = process.StandardOutput.BaseStream.CopyToAsync(buffer);
                var clock = Stopwatch.StartNew();
                while (!process.WaitForExit(50))
                {
                    cancel.ThrowIfCancellationRequested();
                    if (clock.Elapsed.TotalSeconds > timeout) throw new TimeoutException("读取文件超时。");
                }
                copy.GetAwaiter().GetResult();
                if (process.ExitCode != 0 || buffer.Length == 0)
                    throw new InvalidDataException("无法读取媒体，请检查格式或文件完整性。");
                return buffer.ToArray();
            }
            finally
            {
                if (!process.HasExited) { process.Kill(); process.WaitForExit(1500); }
            }
        }
    }

    internal const string Formats = "mov,mp4,m4a,3gp,3g2,mj2,matroska,webm,avi,asf,mpegts,ogg," +
        "image2,jpeg_pipe,png_pipe,bmp_pipe,webp_pipe,tiff_pipe,gif,apng,avif";

    internal static byte[] DesktopImage(string file, Size size, CancellationToken cancel)
    {
        string path = LocalFile(file);
        if (!IsImage(path)) throw new InvalidDataException("系统壁纸只接受图片。");
        string dimensions = size.Width + ":" + size.Height;
        string args = "-nostdin -threads 2 -filter_threads 2 -i \"" + path + "\" -map 0:V:0 -an -vf scale=" +
            dimensions + ":force_original_aspect_ratio=increase:reset_sar=1:flags=lanczos,crop=" + dimensions +
            " -frames:v 1 -threads 1 -pix_fmt rgb24 -c:v png -compression_level 3 -f image2pipe pipe:1";
        return ReadOutput("ffmpeg.exe", args, 30, cancel);
    }

    internal static Bitmap DecodeWebP(byte[] data, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        string path = Path.Combine(Path.GetTempPath(), "YinglanPoster-" + Guid.NewGuid().ToString("N") + ".webp");
        try
        {
            File.WriteAllBytes(path, data);
            byte[] output = ReadOutput("ffmpeg.exe", "-nostdin -threads 1 -filter_threads 1 -i \"" + path +
                "\" -vf scale=440:248:force_original_aspect_ratio=increase,crop=440:248 -frames:v 1 " +
                "-threads 1 -c:v mjpeg -q:v 3 -f image2pipe pipe:1", 12, cancel);
            using (var stream = new MemoryStream(output))
            using (var image = Image.FromStream(stream)) return new Bitmap(image);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    public static void Verify(string path, CancellationToken cancel)
    {
        string args = "-xerror -nostdin -threads 3 -i \"" + path + "\" -map 0:V:0 -an -sn -dn " +
            "-fps_mode passthrough -progress pipe:1 -nostats -f null -";
        string log = Encoding.ASCII.GetString(ReadOutput("ffmpeg.exe", args, 300, cancel));
        if (!log.Contains("progress=end")) throw new InvalidDataException("媒体未能完整解码。");
    }

    public static Wallpaper Inspect(string file, string title, string source, CancellationToken cancel)
    {
        string path = LocalFile(file);
        string input = " -i \"" + path + "\" ";
        string raw = Encoding.UTF8.GetString(ReadOutput("ffprobe.exe",
            "-select_streams V:0 -show_entries stream=width,height:format=duration -of default=nw=1 " + input, 20, cancel));
        var values = raw.Split(new[] { '\r','\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Split('=')).Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0], pair => pair[1]);
        if (!values.ContainsKey("width") || !values.ContainsKey("height"))
            throw new InvalidDataException("未检测到可用的图像或视频。");
        Size size = new Size(int.Parse(values["width"]), int.Parse(values["height"]));
        double seconds = 0;
        if (!IsImage(path) && values.ContainsKey("duration"))
            double.TryParse(values["duration"], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds);
        if (size.Width < 1 || size.Height < 1 || (long)size.Width * size.Height > 100000000)
            throw new InvalidDataException("图像尺寸无效或超过一亿像素。");
        string seek = seconds > 1 ? "-ss 0.5 " : "";
        byte[] jpeg = ReadOutput("ffmpeg.exe", "-nostdin -threads 2 -filter_threads 1 " + seek + input +
            "-map 0:V:0 -an -vf scale=736:414:force_original_aspect_ratio=increase:reset_sar=1,crop=736:414 " +
            "-frames:v 1 -threads 1 -c:v mjpeg -q:v 3 -f image2pipe pipe:1", 20, cancel);
        using (var bytes = new MemoryStream(jpeg))
        using (var image = Image.FromStream(bytes))
            return new Wallpaper(path, title, source, size, seconds, new Bitmap(image));
    }
}

internal sealed class Library
{
    public readonly string Folder;
    private readonly string catalog;

    public Library(string root)
    {
        Folder = Path.Combine(root, "media");
        catalog = Path.Combine(root, "library.tsv");
    }

    public IEnumerable<string[]> Entries()
    {
        if (!File.Exists(catalog)) yield break;
        foreach (var line in File.ReadLines(catalog, Encoding.UTF8).Skip(1))
        {
            var fields = line.Split('\t');
            if (fields.Length < 3) throw new InvalidDataException("壁纸目录格式错误。");
            if (!Path.IsPathRooted(fields[0])) fields[0] = Path.Combine(Folder, fields[0]);
            yield return fields;
        }
    }

    public void Save(IEnumerable<Wallpaper> collection)
    {
        var lines = new List<string> { "文件\t名称\t来源页面\t宽度\t高度\t时长（秒）" };
        foreach (Wallpaper item in collection)
        {
            string path = String.Equals(Path.GetDirectoryName(item.Path), Folder, StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(item.Path) : item.Path;
            lines.Add(String.Join("\t", path, item.Name.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '),
                item.Source, item.Resolution.Width.ToString(),
                item.Resolution.Height.ToString(), item.Duration.ToString("0.###", CultureInfo.InvariantCulture)));
        }
        string temp = catalog + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temp, lines, new UTF8Encoding(true));
            if (File.Exists(catalog)) File.Replace(temp, catalog, null);
            else File.Move(temp, catalog);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

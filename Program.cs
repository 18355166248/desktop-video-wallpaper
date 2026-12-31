using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("映岚")]
[assembly: System.Reflection.AssemblyProduct("映岚")]
[assembly: System.Reflection.AssemblyDescription("本地图片与动态壁纸")]
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using (var instance = new InstanceChannel(@"Local\Skydive.Yinglan.Show"))
        {
            if (!instance.Primary) return;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var panel = new Controller(args.Length > 0 ? args[0] : null, instance))
            {
                try { Application.Run(panel); }
                finally { panel.StopPlayback(); }
            }
        }
    }
}

internal sealed partial class Controller : PanelForm
{
    private readonly Library library = new Library(AppDomain.CurrentDomain.BaseDirectory);
    private readonly List<Wallpaper> items = new List<Wallpaper>();
    private readonly CancellationTokenSource closing = new CancellationTokenSource();
    private readonly ToolTip tips = new ToolTip();
    private readonly Label summary, now, details;
    private readonly ActionControl import, discover, stop, hao;
    private Gallery gallery;
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 400 };
    private readonly Player player;
    private bool busy;
    private volatile bool exiting;
    private string message;
    private DateTime until;

    public Controller(string initialPath, InstanceChannel instance) : base(1040, 690)
    {
        Text = Application.ProductName;
        preview = new Sheet(U(18));
        footer = new Sheet(U(18));
        libraryCard = new Sheet(U(18));
        rowTitle = new Font(Font.FontFamily, 14 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        title = Caption("本地壁纸库", 24, 12, 196, 36, 13, true, Ink);
        summary = Caption("正在读取壁纸…", 26, 49, 480, 24, 10, false, Muted);
        import = ActionButton("本地导入", 522, 25, 138, false);
        import.Symbol = "add";
        discover = ActionButton("在线壁纸", 674, 25, 146, false);
        discover.Symbol = "globe";
        tips.SetToolTip(discover, "发现在线壁纸");
        discover.Click += delegate { OpenGallery(Feed.Wallhaven); };
        hao = ActionButton("哲风视频", 0, 0, 133, false);
        hao.Symbol = "play";
        hao.Click += delegate { OpenGallery(Feed.HaoVideo); };
        tips.SetToolTip(hao, "浏览并预览哲风动态壁纸");
        Controls.Add(hao);
        import.Click += delegate { Browse(); };
        stop = ActionButton("停止并恢复", 676, 23, 144, false);
        stop.Symbol = "stop";
        stop.Click += delegate { StopOrRestore(); };
        now = Caption("", 25, 13, 640, 31, 12, true, Ink);
        details = Caption("", 26, 47, 640, 26, 9.5f, false, Muted);
        footer.Controls.AddRange(new Control[] { now, details, stop });
        player = new Player(Notify);
        SetupPreview();
        SetupBackground(instance);
        Activated += delegate { if (!busy && !exiting) ReadSystemWallpaper(); };
        RefreshState();
        Shown += async delegate {
            timer.Start();
            await LoadLibrary(initialPath);
        };
        FormClosing += ClosingManager;
        FormClosed += delegate {
            timer.Dispose();
            DisposePreview();
            tips.Dispose();
            foreach (var item in items) if (item.Cover != null) item.Cover.Dispose();
        };
    }

    private void OpenGallery(Feed initial)
    {
        StopPreview();
        if (gallery == null || gallery.IsDisposed)
        {
            gallery = new Gallery(new Acquisition(library.Folder), HasSource, Accept, initial);
            gallery.Show(this);
            return;
        }
        if (gallery.WindowState == FormWindowState.Minimized) gallery.WindowState = FormWindowState.Normal;
        if (initial == Feed.HaoVideo) gallery.BrowseHao();
        gallery.Activate();
    }

    private async Task LoadLibrary(string initialPath)
    {
        busy = true;
        RefreshState();
        try
        {
            foreach (string[] fields in library.Entries())
            {
                try { items.Add(await ReadItem(fields[0], fields[1], fields[2])); }
                catch (OperationCanceledException) { return; }
                catch (Exception error)
                {
                    items.Add(new Wallpaper(fields[0], fields[1], fields[2], Size.Empty, 0, null));
                    ShowMessage(error.Message);
                }
                if (exiting) return;
            }
        }
        catch (Exception error) { ShowMessage(error.Message); }
        finally { busy = false; }
        if (exiting) return;
        ReadSystemWallpaper();
        Rebuild(items.FirstOrDefault(CurrentImage));
        if (!String.IsNullOrWhiteSpace(initialPath)) await ImportFiles(new[] { initialPath });
    }

    private Task<Wallpaper> ReadItem(string path, string title, string source)
    {
        return Task.Run(() => MediaTools.Inspect(path, title, source, closing.Token), closing.Token);
    }

    private async void Browse()
    {
        using (var dialog = new OpenFileDialog {
            Title = "导入图片或视频", InitialDirectory = Directory.Exists(library.Folder) ? library.Folder : "",
            Multiselect = true, RestoreDirectory = true,
            Filter = "图片和视频|" + MediaTools.Pictures + ";" + MediaTools.Videos +
                     "|静态图片|" + MediaTools.Pictures + "|视频|" + MediaTools.Videos
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK) await ImportFiles(dialog.FileNames);
        }
    }

    internal async Task ImportFiles(string[] files)
    {
        busy = true;
        RefreshState();
        string failure = null;
        Wallpaper first = null;
        foreach (string file in files)
        {
            try
            {
                string path = MediaTools.LocalFile(file);
                var item = items.Find(i => String.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
                if (item == null || item.Cover == null)
                {
                    var fresh = await ReadItem(path, item == null ? Path.GetFileNameWithoutExtension(path) : item.Name,
                        item == null ? "" : item.Source);
                    if (exiting) { fresh.Cover.Dispose(); return; }
                    var updated = new[] { fresh }.Concat(items.Where(i => i != item)).ToList();
                    try { library.Save(updated); }
                    catch { fresh.Cover.Dispose(); throw; }
                    items.Remove(item);
                    items.Insert(0, fresh);
                    item = fresh;
                }
                if (first == null) first = item;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error) { failure = error.Message; }
        }
        if (exiting) return;
        busy = false;
        Rebuild(first ?? Selected);
        if (failure != null) ShowMessage(failure);
    }

    private bool HasSource(string source)
    {
        return items.Any(i => i.Source == source && File.Exists(i.Path) && i.Cover != null);
    }

    private bool Accept(Wallpaper item)
    {
        var known = items.Find(i => String.Equals(i.Path, item.Path, StringComparison.OrdinalIgnoreCase));
        if (exiting || (known != null && known.Cover != null))
        {
            item.Cover.Dispose();
            return false;
        }
        var updated = new[] { item }.Concat(items.Where(i => i != known));
        try { library.Save(updated); }
        catch { item.Cover.Dispose(); throw; }
        if (known != null) items.Remove(known);
        items.Insert(0, item);
        Rebuild(item);
        ShowMessage("已加入本地库。查看预览后，可选择应用到主屏。");
        return true;
    }

    private void Remove(Wallpaper item)
    {
        if (busy || SettingImage) return;
        try { library.Save(items.Where(i => i != item)); }
        catch (Exception error) { ShowMessage(error.Message); return; }
        if (item == player.Active) StopPlayback();
        else if (item == player.Loading) player.CancelNext();
        items.Remove(item);
        Rebuild(null);
        if (item.Cover != null) item.Cover.Dispose();
        ShowMessage("已移出壁纸库，原文件保留在本地。");
    }

    private void ApplyItem(Wallpaper item)
    {
        if (busy || SettingImage || item == null) return;
        StopPreview();
        if (item.Cover == null) { ShowMessage("请重新导入此文件。"); return; }
        until = DateTime.MinValue;
        try { player.Select(item); }
        catch (Exception error) { ShowMessage(error.Message); }
        RefreshState();
    }

    private void Notify()
    {
        if (exiting) return;
        try { BeginInvoke((Action)(() => PaintNext(false))); }
        catch (InvalidOperationException) { if (!exiting) throw; }
    }

    private void PaintNext(bool check)
    {
        if (exiting) return;
        var before = player.Active;
        var loading = player.Loading;
        try { player.Update(check); }
        catch (Exception error) { ShowMessage(error.Message); }
        if (before != player.Active || loading != player.Loading || (check && !background)) RefreshState();
    }

    private void ShowMessage(string text)
    {
        message = text;
        until = DateTime.UtcNow.AddSeconds(6);
        if (!exiting) RefreshState();
    }

    private void RefreshState()
    {
        UpdateBackground();
        import.Enabled = !busy && !SettingImage;
        discover.Enabled = hao.Enabled = !busy && !SettingImage;
        bool applied = (UsingLayer || pinned != null) && !SettingImage;
        stop.Text = SystemVisible ? "恢复原壁纸" : "停止并恢复";
        tips.SetToolTip(stop, SystemVisible ? "恢复设置图片之前的 Windows 桌面背景" : "停止临时显示或视频，显示当前 Windows 壁纸");
        if (stop.Enabled != applied) { stop.Enabled = applied; footer.Invalidate(); }
        UpdateSelection();
        now.Text = SettingImage ? "正在设置系统壁纸…" :
            SystemVisible ? "系统壁纸    " + pinned.Title :
            player.Recovering ? "正在重新连接桌面…" :
            player.Loading != null ? "正在加载    " + player.Loading.Name :
            player.Active == null ? "未应用壁纸" : (player.Active.IsImage ? "正在显示    " : "正在播放    ") + player.Active.Name;
        string output = SystemVisible ? "主屏图片由 Windows 显示   ·   退出后保留" :
            player.Active == null ? "图片可设为系统壁纸   ·   视频可在托盘播放" :
            player.Active.IsImage ? String.Format("主屏输出  {0} × {1}    ·    静态图片", player.Output.Width, player.Output.Height) :
            String.Format("主屏输出  {0} × {1}    ·    {2}    ·    静音循环", player.Output.Width, player.Output.Height,
                player.Rate > 0 ? player.Rate.ToString("0.0") + " 帧/秒" : "正在统计帧率");
        details.Text = SettingImage ? "正在准备主屏图片…" : busy ? "正在读取壁纸信息…" : DateTime.UtcNow < until ? message : output;
        tips.SetToolTip(details, details.Text);
    }

    public void StopPlayback()
    {
        if (!IsDisposed) StopPreview();
        player.Stop();
        if (!exiting && !IsDisposed) RefreshState();
    }
}
